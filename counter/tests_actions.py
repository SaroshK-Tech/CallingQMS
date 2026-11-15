"""Calling tickets from the counter dashboard.

Regression: ``start_call`` compared the *UTC* date of ``ticket.created_at`` with
the *local* date, so every ticket dispensed between local midnight and the UTC
offset (00:00–05:00 in Asia/Karachi) was rejected as ``not_today`` and the
dashboard click did nothing.  The same local-date rule must apply everywhere.
"""
import json
from datetime import timedelta

from channels.routing import URLRouter
from channels.testing import WebsocketCommunicator
from django.contrib.auth.models import User
from django.test import Client, TestCase, TransactionTestCase
from django.urls import path
from django.utils import timezone

from core import queueing
from core.models import Counter, CounterUser, Service, Ticket, TicketCall
from counter.consumers import DashboardConsumer


def today_at(hour, minute=0):
    """``hour:minute`` today, in the server's timezone."""
    return timezone.localtime(timezone.now()).replace(
        hour=hour, minute=minute, second=0, microsecond=0
    )


class LocalDayTests(TestCase):
    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A', is_usual=True)
        self.counter = Counter.objects.create(name='Counter 1', display_name='Counter 1')

    def ticket(self, at, number=1):
        ticket = Ticket.objects.create(service=self.service, number=number)
        Ticket.objects.filter(id=ticket.id).update(created_at=at)
        ticket.refresh_from_db()
        return ticket

    def test_is_today_uses_the_local_date_not_the_utc_date(self):
        just_after_midnight = today_at(0, 5)

        self.assertEqual(queueing.local_date(just_after_midnight), timezone.localdate())
        self.assertTrue(queueing.is_today(just_after_midnight))
        self.assertFalse(queueing.is_today(today_at(0, 5) - timedelta(days=1)))
        self.assertFalse(queueing.is_today(None))

    def test_ticket_dispensed_just_after_local_midnight_can_be_called(self):
        ticket = self.ticket(today_at(0, 5))

        # It is listed in the dashboard's waiting queue …
        self.assertIn(ticket, queueing.waiting_queryset(self.counter))

        # … and clicking it must actually call it.
        call, reason = queueing.start_call(self.counter, ticket)

        self.assertEqual(reason, 'called')
        self.assertIsNotNone(call)
        self.assertEqual(queueing.active_call(self.counter).ticket_id, ticket.id)

    def test_yesterdays_ticket_is_still_rejected(self):
        ticket = self.ticket(today_at(0, 5) - timedelta(days=1))

        call, reason = queueing.start_call(self.counter, ticket)

        self.assertIsNone(call)
        self.assertEqual(reason, 'not_today')


class ActionEndpointTests(TestCase):
    """The HTTP fallback used when the dashboard's WebSocket is unavailable."""

    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A', is_usual=True)
        self.counter = Counter.objects.create(name='Counter 1', display_name='Counter 1')
        self.user = User.objects.create_user('user1', password='user123')
        CounterUser.objects.create(user=self.user, counter=self.counter)
        self.client.force_login(self.user)
        self.url = '/counter/api/action/'

    def post(self, payload):
        return self.client.post(
            self.url, data=json.dumps(payload), content_type='application/json'
        )

    def test_call_ticket_calls_it_and_returns_the_payload(self):
        ticket = Ticket.objects.create(service=self.service, number=1)

        response = self.post({'action': 'call_ticket', 'ticket_id': ticket.id})

        self.assertEqual(response.status_code, 200)
        body = response.json()
        self.assertEqual(body['type'], 'ok')
        self.assertEqual(body['payloads'][0]['type'], 'ticket_called')
        self.assertEqual(body['payloads'][0]['ticket_number'], 'A001')
        self.assertEqual(queueing.active_call(self.counter).ticket_id, ticket.id)

    def test_rejected_call_explains_why(self):
        ticket = Ticket.objects.create(service=self.service, number=1)
        Ticket.objects.filter(id=ticket.id).update(
            created_at=today_at(0, 5) - timedelta(days=1)
        )

        response = self.post({'action': 'call_ticket', 'ticket_id': ticket.id})

        body = response.json()
        self.assertEqual(body['type'], 'action_error')
        self.assertEqual(body['reason'], 'not_today')
        self.assertTrue(body['message'])
        self.assertFalse(TicketCall.objects.filter(ticket=ticket).exists())

    def test_unknown_ticket_is_reported_instead_of_ignored(self):
        response = self.post({'action': 'call_ticket', 'ticket_id': 999999})

        self.assertEqual(response.json()['type'], 'action_error')
        self.assertEqual(response.json()['reason'], 'not_found')

    def test_requires_a_logged_in_counter_user(self):
        self.client.logout()

        response = self.post({'action': 'call_ticket', 'ticket_id': 1})

        self.assertIn(response.status_code, (302, 403))

    def test_dashboard_page_hands_out_a_csrf_token_for_the_fallback(self):
        ticket = Ticket.objects.create(service=self.service, number=1)
        client = Client(enforce_csrf_checks=True)
        client.force_login(self.user)

        page = client.get('/counter/dashboard/')
        token = page.cookies['csrftoken'].value

        response = client.post(
            self.url,
            data=json.dumps({'action': 'call_ticket', 'ticket_id': ticket.id}),
            content_type='application/json',
            HTTP_X_CSRFTOKEN=token,
        )

        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json()['type'], 'ok')
        self.assertEqual(queueing.active_call(self.counter).ticket_id, ticket.id)


class DashboardWebSocketActionTests(TransactionTestCase):
    APP = URLRouter([
        path('ws/dashboard/<int:counter_id>/', DashboardConsumer.as_asgi()),
    ])

    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A', is_usual=True)
        self.counter = Counter.objects.create(name='Counter 1', display_name='Counter 1')
        self.counter.services.add(self.service)

    async def test_calling_a_ticket_dispensed_after_local_midnight_reports_the_call(self):
        ticket = await self._ticket(today_at(0, 5))
        dash = WebsocketCommunicator(self.APP, f'/ws/dashboard/{self.counter.id}/')
        self.assertTrue(await dash.connect())

        await dash.send_json_to({'action': 'call_ticket', 'ticket_id': ticket.id})
        message = await dash.receive_json_from(timeout=3)

        self.assertEqual(message['type'], 'ticket_called')
        self.assertEqual(message['ticket_number'], 'A001')
        await dash.disconnect()

    async def test_rejected_call_answers_with_an_action_error(self):
        ticket = await self._ticket(today_at(0, 5) - timedelta(days=1))
        dash = WebsocketCommunicator(self.APP, f'/ws/dashboard/{self.counter.id}/')
        self.assertTrue(await dash.connect())

        await dash.send_json_to({'action': 'call_ticket', 'ticket_id': ticket.id})
        message = await dash.receive_json_from(timeout=3)

        self.assertEqual(message['type'], 'action_error')
        self.assertEqual(message['reason'], 'not_today')
        self.assertEqual(message['action'], 'call_ticket')
        await dash.disconnect()

    async def _ticket(self, created_at):
        from channels.db import database_sync_to_async

        ticket = await database_sync_to_async(Ticket.objects.create)(
            service=self.service, number=1
        )
        await database_sync_to_async(
            Ticket.objects.filter(id=ticket.id).update
        )(created_at=created_at)
        return ticket
