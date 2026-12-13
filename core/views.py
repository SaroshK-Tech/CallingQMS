from django.shortcuts import get_object_or_404, redirect, render
from django.urls import reverse
from django.utils.http import urlencode

from core.models import Feedback, Ticket

# Shown as big touch targets on the feedback terminal.  ``value`` is what is
# stored in ``Feedback.rating`` (1-5).
RATING_OPTIONS = (
    {'value': 1, 'emoji': '\U0001F621', 'label': 'Very bad'},   # 😡
    {'value': 2, 'emoji': '\U0001F641', 'label': 'Bad'},        # 🙁
    {'value': 3, 'emoji': '\U0001F610', 'label': 'Okay'},       # 😐
    {'value': 4, 'emoji': '\U0001F642', 'label': 'Good'},       # 🙂
    {'value': 5, 'emoji': '\U0001F604', 'label': 'Excellent'},  # 😄
)


def _feedback_counter(ticket, existing=None):
    """Counter credited with the feedback (kept stable across updates)."""
    last_call = (
        ticket.calls.filter(served=True).select_related('counter')
        .order_by('-served_at', '-id').first()
        or ticket.calls.select_related('counter').order_by('-called_at', '-id').first()
    )
    return (
        (existing.counter if existing and existing.counter else None)
        or ticket.current_counter
        or (last_call.counter if last_call else None)
    )


def _save_feedback(ticket, rating, comment=None):
    existing = Feedback.objects.filter(ticket=ticket).first()
    if comment is None:
        # The emoji terminal has no comment box; keep any earlier comment.
        comment = existing.comment if existing else ''
    feedback, _ = Feedback.objects.update_or_create(
        ticket=ticket,
        defaults={
            'counter': _feedback_counter(ticket, existing),
            'rating': rating,
            'comment': comment,
            'source': Feedback.Source.PUBLIC,
        },
    )
    return feedback


def resolve_feedback_code(code):
    """Find the ticket for a scanned QR code or a typed ticket number."""
    code = (code or '').strip()
    if not code:
        return None
    return Ticket.by_ticket_number(code) or Ticket.from_qr_code(code)


def public_feedback(request, ticket_number):
    """Public per-ticket feedback page.

    The URL is printed on the kiosk receipt and shown in the ticket popup, so a
    client can rate the visit from a phone even after leaving the counter.
    """
    ticket = Ticket.by_ticket_number(ticket_number)
    if ticket is None:
        raise Http404('No ticket with that number.')
    existing = Feedback.objects.filter(ticket=ticket).first()
    error = None

    if request.method == 'POST':
        try:
            rating = int(request.POST.get('rating', ''))
        except (TypeError, ValueError):
            rating = 0

        if rating < 1 or rating > 5:
            error = 'Please choose a rating between 1 and 5 stars.'
        else:
            _save_feedback(
                ticket,
                rating,
                comment=(request.POST.get('comment') or '').strip(),
            )
            return redirect(
                reverse('public_feedback', args=[ticket.ticket_number]) + '?done=1'
            )

    return render(request, 'feedback/public_feedback.html', {
        'ticket': ticket,
        'feedback': existing,
        'done': request.GET.get('done') == '1',
        'error': error,
        'rating_values': range(1, 6),
    })


def feedback_screen(request):
    """Attract screen for the PC with the receipt QR scanner.

    The scanner is a keyboard wedge: it types the ``DDMMYY`` + serial code and
    presses Enter, which submits the form to :func:`feedback_scan`.
    """
    return render(request, 'feedback/feedback_screen.html')


def feedback_scan(request):
    """Resolve a scanned receipt QR and show/save the five-emoji rating."""
    code = (request.POST.get('code') or request.GET.get('code') or '').strip()
    if not code:
        return redirect('feedback_screen')

    ticket = resolve_feedback_code(code)
    if ticket is None:
        return render(request, 'feedback/feedback_terminal.html', {
            'code': code,
            'ticket': None,
            'not_found': True,
            'rating_options': RATING_OPTIONS,
        })

    existing = Feedback.objects.filter(ticket=ticket).first()
    error = None

    if request.method == 'POST':
        try:
            rating = int(request.POST.get('rating', ''))
        except (TypeError, ValueError):
            rating = 0

        if rating < 1 or rating > 5:
            error = 'Please tap one of the five faces.'
        else:
            _save_feedback(ticket, rating)
            # Redirect so a refresh cannot submit the rating twice.
            return redirect(
                f"{reverse('feedback_scan')}?"
                f"{urlencode({'code': code, 'done': '1'})}"
            )

    return render(request, 'feedback/feedback_terminal.html', {
        'code': code,
        'ticket': ticket,
        'feedback': existing,
        'done': request.GET.get('done') == '1',
        'error': error,
        'rating_options': RATING_OPTIONS,
    })
