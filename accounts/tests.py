from datetime import timedelta

from django.contrib.auth.models import Group, User
from django.test import TestCase
from django.utils import timezone

from accounts.views import STAFF_GROUP
from core.models import Counter, CounterUser, Feedback, Service, Ticket, TicketCall


class StaffDashboardAccessTests(TestCase):
    def setUp(self):
        self.counter = Counter.objects.create(name='Cash', display_name='Cash')
        self.service = Service.objects.create(name='General', prefix='A', is_usual=True)
        self.staff = User.objects.create_user('staff1', password='pass', is_staff=False)
        group, _ = Group.objects.get_or_create(name=STAFF_GROUP)
        self.staff.groups.add(group)

    def test_staff_group_member_reaches_the_staff_dashboard(self):
        self.client.force_login(self.staff)

        response = self.client.get('/accounts/staff/')

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, 'Staff dashboard')

    def test_staff_is_redirected_from_the_login_landing_page(self):
        self.client.force_login(self.staff)

        response = self.client.get('/accounts/')

        self.assertRedirects(response, '/accounts/staff/')

    def test_a_plain_user_without_the_group_is_denied(self):
        user = User.objects.create_user('plain', password='pass')
        self.client.force_login(user)

        response = self.client.get('/accounts/staff/')

        self.assertEqual(response.status_code, 403)

    def test_a_staff_login_is_not_a_django_admin(self):
        self.client.force_login(self.staff)

        self.assertFalse(self.staff.is_staff)
        self.assertFalse(self.staff.is_superuser)

    def test_superuser_can_use_the_staff_dashboard(self):
        admin = User.objects.create_superuser('admin1', 'a@example.com', 'pass')
        self.client.force_login(admin)

        response = self.client.get('/accounts/staff/')

        self.assertEqual(response.status_code, 200)


class StaffDashboardStatsTests(TestCase):
    def setUp(self):
        self.counter = Counter.objects.create(name='Cash', display_name='Cash')
        self.service = Service.objects.create(name='General', prefix='A', is_usual=True)
        self.staff = User.objects.create_user('staff2', password='pass', is_staff=False)
        group, _ = Group.objects.get_or_create(name=STAFF_GROUP)
        self.staff.groups.add(group)
        self.operator = User.objects.create_user('cash', password='pass')
        CounterUser.objects.create(user=self.operator, counter=self.counter)
        self.client.force_login(self.staff)

    def call(self, number, seconds, at=None):
        ticket = Ticket.objects.create(service=self.service, number=number)
        call = TicketCall.objects.create(
            ticket=ticket,
            counter=self.counter,
            served=True,
            served_at=at or timezone.now(),
            duration_seconds=seconds,
        )
        return ticket, call

    def test_average_serving_time_is_shown_per_counter_user(self):
        self.call(1, 30)
        self.call(2, 90)

        response = self.client.get('/accounts/staff/')

        self.assertContains(response, self.operator.username)
        self.assertContains(response, '01:00')
        self.assertContains(response, '>2<')

    def test_period_filter_excludes_older_calls(self):
        old = timezone.now() - timedelta(days=10)
        self.call(1, 30)
        self.call(2, 300, at=old)

        today = self.client.get('/accounts/staff/?period=today')
        all_time = self.client.get('/accounts/staff/?period=all')

        self.assertContains(today, '00:30')
        self.assertNotContains(today, '02:45')
        self.assertContains(all_time, '02:45')

    def test_feedbacks_are_listed_with_rating(self):
        ticket, _ = self.call(1, 60)
        Feedback.objects.create(
            ticket=ticket,
            counter=self.counter,
            rating=4,
            comment='Friendly staff',
            source=Feedback.Source.PUBLIC,
        )

        response = self.client.get('/accounts/staff/')

        self.assertContains(response, ticket.ticket_number)
        self.assertContains(response, 'Friendly staff')
        self.assertContains(response, '4 / 5')
