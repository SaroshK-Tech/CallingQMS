from datetime import datetime, time as dt_time, timedelta
from functools import wraps

from django.contrib import messages
from django.contrib.auth import authenticate, login, logout
from django.contrib.auth.decorators import login_required
from django.core.exceptions import PermissionDenied
from django.db.models import Avg, Count
from django.shortcuts import redirect, render
from django.utils import timezone

from core import queueing
from core.models import CounterUser, Feedback, TicketCall

# Django auth group that marks a Staff dashboard user.  Deliberately separate
# from ``User.is_staff``: that flag grants the Django admin, which a Staff user
# must not have.  SuperAdmins keep full database access through ``/admin/``.
STAFF_GROUP = 'Staff'

PERIODS = {
    'today': ('Today', 1),
    '7': ('Last 7 days', 7),
    '30': ('Last 30 days', 30),
    'all': ('All time', None),
}
DEFAULT_PERIOD = 'today'


def is_staff_user(user):
    """Staff dashboard access: SuperAdmin or a member of the ``Staff`` group."""
    return bool(
        user.is_authenticated
        and (user.is_superuser or user.groups.filter(name=STAFF_GROUP).exists())
    )


def staff_required(view):
    @login_required
    @wraps(view)
    def wrapper(request, *args, **kwargs):
        if not is_staff_user(request.user):
            raise PermissionDenied
        return view(request, *args, **kwargs)

    return wrapper


def login_view(request):
    if request.user.is_authenticated:
        return redirect('dashboard')
    if request.method == 'POST':
        username = request.POST.get('username', '').strip()
        password = request.POST.get('password', '')
        user = authenticate(request, username=username, password=password)
        if user is not None:
            login(request, user)
            return redirect('dashboard')
        messages.error(request, 'Invalid username or password.')
    return render(request, 'accounts/login.html')


@login_required
def logout_view(request):
    logout(request)
    return redirect('login')


@login_required
def dashboard_view(request):
    profile = getattr(request.user, 'counter_profile', None)
    if profile:
        return redirect('counter_dashboard')
    if is_staff_user(request.user):
        return redirect('staff_dashboard')
    return redirect('admin:index')


def _period_start(period):
    """Local midnight that starts ``period`` (``None`` for all time)."""
    label, days = PERIODS.get(period, PERIODS[DEFAULT_PERIOD])
    if days is None:
        return None
    day = timezone.localdate() - timedelta(days=days - 1)
    return timezone.make_aware(datetime.combine(day, dt_time.min))


def _resolve_period(request):
    period = request.GET.get('period', DEFAULT_PERIOD)
    if period not in PERIODS:
        period = DEFAULT_PERIOD
    return period, _period_start(period)


def _user_rows(start):
    """Per-counter average serving time and feedback, for every station login."""
    rows = []
    profiles = (
        CounterUser.objects
        .select_related('user', 'counter')
        .order_by('counter__name', 'user__username')
    )
    for profile in profiles:
        calls = TicketCall.objects.filter(
            counter=profile.counter,
            served=True,
            cancelled=False,
            no_show=False,
        )
        feedbacks = Feedback.objects.filter(counter=profile.counter)
        if start is not None:
            calls = calls.filter(served_at__gte=start)
            feedbacks = feedbacks.filter(created_at__gte=start)

        call_stats = calls.aggregate(total=Count('id'), avg=Avg('duration_seconds'))
        rating_stats = feedbacks.aggregate(total=Count('id'), avg=Avg('rating'))
        avg_seconds = call_stats['avg'] or 0
        rows.append({
            'user': profile.user,
            'counter': profile.counter,
            'calls': call_stats['total'] or 0,
            'avg_seconds': avg_seconds,
            'avg_duration': queueing.format_duration(avg_seconds),
            'feedbacks': rating_stats['total'] or 0,
            'avg_rating': round(rating_stats['avg'] or 0, 2),
        })

    rows.sort(key=lambda row: (-row['calls'], row['user'].username.lower()))
    return rows


@staff_required
def staff_dashboard(request):
    period, start = _resolve_period(request)

    feedbacks = (
        Feedback.objects
        .select_related('ticket', 'ticket__service', 'counter')
        .order_by('-created_at')
    )
    if start is not None:
        feedbacks = feedbacks.filter(created_at__gte=start)

    feedback_stats = feedbacks.aggregate(total=Count('id'), avg=Avg('rating'))
    user_rows = _user_rows(start)

    return render(request, 'accounts/staff_dashboard.html', {
        'period': period,
        'periods': PERIODS,
        'period_label': PERIODS[period][0],
        'feedback_stats': feedback_stats,
        'feedback_avg_rating': round(feedback_stats['avg'] or 0, 2),
        'feedbacks': list(feedbacks[:300]),
        'user_rows': user_rows,
        'staff_group': STAFF_GROUP,
    })
