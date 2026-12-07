from django.test import TestCase
from django.utils import timezone

from core.models import Counter, GlitchPixel, Service, Ticket, TicketCall


class DisplayBoardTests(TestCase):
    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A')
        self.cash = Counter.objects.create(name='Counter 1', display_name='Cash Counter')
        self.blood = Counter.objects.create(name='Counter 2', display_name='Room 1 Blood Collection')
        self.xray = Counter.objects.create(name='Counter 3', display_name='Room 2 X-ray')
        self.physical = Counter.objects.create(name='Counter 4', display_name='Room 3 Physical Examination')
        self.other = Counter.objects.create(name='Counter 5', display_name='Registration')

    def make_call(self, number, counter, status=Ticket.Status.CALLED, served=False):
        ticket = Ticket.objects.create(
            service=self.service,
            ticket_number=number,
            number=int(number.lstrip('A')),
            status=status,
            current_counter=counter,
        )
        return TicketCall.objects.create(ticket=ticket, counter=counter, served=served)

    def board(self):
        response = self.client.get('/display/')
        self.assertEqual(response.status_code, 200)
        return response.context['state']

    def station(self, state, key):
        return next(row for row in state['stations'] if row['key'] == key)

    def test_cash_counter_is_featured_and_stations_show_their_calls(self):
        self.make_call('A001', self.cash)
        self.make_call('A002', self.blood)
        self.make_call('A003', self.xray)
        self.make_call('A004', self.other)

        state = self.board()

        self.assertEqual(state['cash']['ticket_number'], 'A001')
        self.assertTrue(state['cash']['active'])
        self.assertEqual(state['cash']['label'], 'Cash Counter')

        self.assertEqual(
            [row['name'] for row in state['stations']],
            ['Room 1 Blood Collection', 'Room 2 X-ray', 'Room 3 Physical Examination'],
        )
        self.assertEqual(
            [row['ticket_number'] for row in state['stations']],
            ['A002', 'A003', '---'],
        )
        self.assertEqual(
            [row['active'] for row in state['stations']],
            [True, True, False],
        )

    def test_rows_never_collapse_when_idle(self):
        state = self.board()

        self.assertEqual(state['cash']['ticket_number'], '---')
        self.assertFalse(state['cash']['active'])
        self.assertEqual(len(state['stations']), 3)
        self.assertEqual(
            [row['ticket_number'] for row in state['stations']],
            ['---', '---', '---'],
        )

    def test_the_same_ticket_can_be_active_at_two_stations(self):
        ticket = Ticket.objects.create(
            service=self.service,
            ticket_number='A001',
            number=1,
            status=Ticket.Status.CALLED,
            current_counter=self.cash,
        )
        TicketCall.objects.create(ticket=ticket, counter=self.cash)
        TicketCall.objects.create(ticket=ticket, counter=self.blood)

        state = self.board()

        self.assertEqual(state['cash']['ticket_number'], 'A001')
        self.assertEqual(self.station(state, 'blood')['ticket_number'], 'A001')

    def test_serving_a_ticket_at_one_station_keeps_it_on_the_other(self):
        ticket = Ticket.objects.create(
            service=self.service,
            ticket_number='A001',
            number=1,
            status=Ticket.Status.COMPLETED,
            current_counter=self.blood,
        )
        TicketCall.objects.create(
            ticket=ticket, counter=self.cash, served=True,
            served_at=timezone.now(), duration_seconds=60,
        )
        TicketCall.objects.create(ticket=ticket, counter=self.blood)

        state = self.board()

        self.assertFalse(state['cash']['active'])
        self.assertEqual(self.station(state, 'blood')['ticket_number'], 'A001')

    def test_latest_call_wins_per_counter(self):
        self.make_call('A001', self.blood)
        self.make_call('A002', self.blood)

        state = self.board()

        self.assertEqual(self.station(state, 'blood')['ticket_number'], 'A002')

    def test_served_and_cancelled_calls_are_hidden(self):
        self.make_call('A001', self.cash)
        self.make_call('A002', self.blood, served=True)
        self.make_call('A003', self.xray, status=Ticket.Status.COMPLETED)
        self.make_call('A004', self.physical, status=Ticket.Status.CANCELLED)

        state = self.board()

        self.assertEqual(state['cash']['ticket_number'], 'A001')
        # A003 was completed at another station but is still open here.
        self.assertEqual(
            [row['ticket_number'] for row in state['stations']],
            ['---', 'A003', '---'],
        )

    def test_calling_the_same_ticket_at_another_counter_keeps_the_old_row(self):
        call = self.make_call('A001', self.blood)
        TicketCall.objects.create(ticket=call.ticket, counter=self.xray)

        state = self.board()

        self.assertEqual(self.station(state, 'blood')['ticket_number'], 'A001')
        self.assertEqual(self.station(state, 'xray')['ticket_number'], 'A001')

    def test_finishing_a_ticket_at_one_counter_keeps_the_other_row(self):
        call = self.make_call('A001', self.blood)
        moved = TicketCall.objects.create(ticket=call.ticket, counter=self.xray)
        # xray finished it; the blood station is still serving the same client.
        moved.served = True
        moved.save(update_fields=['served'])

        state = self.board()

        self.assertEqual(
            [row['ticket_number'] for row in state['stations']],
            ['A001', '---', '---'],
        )

    def test_no_show_calls_are_hidden(self):
        call = self.make_call('A001', self.cash)
        call.no_show = True
        call.served_at = None
        call.save(update_fields=['no_show', 'served_at'])
        call.ticket.status = Ticket.Status.NO_SHOW
        call.ticket.save(update_fields=['status'])

        state = self.board()

        self.assertEqual(state['cash']['ticket_number'], '---')
        self.assertFalse(state['cash']['active'])

    def test_api_returns_cash_and_fixed_stations(self):
        self.make_call('A001', self.cash)
        self.make_call('A002', self.physical)

        payload = self.client.get('/display/api/calls/').json()

        self.assertEqual(payload['cash']['ticket_number'], 'A001')
        self.assertEqual(
            [row['key'] for row in payload['stations']],
            ['blood', 'xray', 'physical'],
        )
        self.assertEqual(
            [row['ticket_number'] for row in payload['stations']],
            ['---', '---', 'A002'],
        )
        self.assertEqual(len(payload['calls']), 2)

    def test_renamed_counter_still_fills_a_row_and_uses_its_display_name(self):
        Counter.objects.all().delete()
        counter = Counter.objects.create(
            name='Counter 6', display_name='Biometric Registration',
        )
        self.make_call('A009', counter)

        state = self.board()

        self.assertEqual(self.station(state, 'blood')['ticket_number'], 'A009')
        self.assertEqual(self.station(state, 'blood')['name'], 'Biometric Registration')
        self.assertEqual(self.station(state, 'blood')['counter_id'], counter.id)

    def test_explicit_slot_places_a_renamed_counter(self):
        counter = Counter.objects.create(
            name='Counter 7', display_name='Doctor Room',
            display_slot=Counter.DisplaySlot.XRAY,
        )
        self.make_call('A010', counter)

        state = self.board()

        self.assertEqual(self.station(state, 'xray')['ticket_number'], 'A010')
        self.assertEqual(self.station(state, 'xray')['name'], 'Doctor Room')
        self.assertEqual(self.station(state, 'blood')['ticket_number'], '---')
        self.assertEqual(self.station(state, 'physical')['ticket_number'], '---')

    def test_changing_display_name_updates_the_row_label(self):
        self.blood.display_name = 'Phlebotomy'
        self.blood.save(update_fields=['display_name'])

        state = self.board()

        self.assertEqual(self.station(state, 'blood')['name'], 'Phlebotomy')
        self.assertEqual(self.station(state, 'blood')['counter_id'], self.blood.id)

    def test_main_counter_display_name_is_used_for_the_feature_card(self):
        self.cash.is_main = True
        self.cash.display_name = 'Billing Desk'
        self.cash.save(update_fields=['is_main', 'display_name'])

        state = self.board()

        self.assertEqual(state['cash']['label'], 'Billing Desk')
        self.assertEqual(state['cash']['counter_id'], self.cash.id)


class CounterDisplayApiTests(TestCase):
    """Single-counter JSON feed for the ESP32 / P10 display panel."""

    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A')
        self.counter = Counter.objects.create(name='Counter 1', display_name='Cash Counter')
        self.other = Counter.objects.create(name='Counter 2', display_name='Room 1 Blood Collection')

    def make_call(self, number, counter, recall_count=0):
        ticket = Ticket.objects.create(
            service=self.service,
            ticket_number=number,
            number=int(number.lstrip('A')),
            status=Ticket.Status.CALLED,
            current_counter=counter,
        )
        return TicketCall.objects.create(
            ticket=ticket,
            counter=counter,
            recall_count=recall_count,
        )

    def test_returns_the_current_call_for_the_requested_counter(self):
        self.make_call('A007', self.counter, recall_count=2)

        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertTrue(payload['active'])
        self.assertEqual(payload['counter_id'], self.counter.id)
        self.assertEqual(payload['counter_name'], 'Cash Counter')
        self.assertEqual(payload['ticket_number'], 'A007')
        self.assertEqual(payload['service'], 'General')
        self.assertEqual(payload['service_prefix'], 'A')
        self.assertEqual(payload['recall_count'], 2)
        self.assertTrue(payload['called_at'])
        self.assertTrue(payload['server_time'])

    def test_idle_counter_returns_an_inactive_payload(self):
        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertFalse(payload['active'])
        self.assertIsNone(payload['ticket_number'])
        self.assertEqual(payload['recall_count'], 0)

    def test_other_counter_calls_are_not_reported(self):
        self.make_call('A001', self.other)

        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertFalse(payload['active'])
        self.assertIsNone(payload['ticket_number'])

    def test_no_show_and_served_calls_are_not_reported(self):
        call = self.make_call('A001', self.counter)
        call.no_show = True
        call.save(update_fields=['no_show'])

        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertFalse(payload['active'])
        self.assertIsNone(payload['ticket_number'])

    def test_unknown_or_inactive_counter_returns_404(self):
        self.counter.is_active = False
        self.counter.save(update_fields=['is_active'])

        response = self.client.get(f'/display/api/counter/{self.counter.id}/')

        self.assertEqual(response.status_code, 404)

    def test_glitch_pixels_of_the_counter_are_reported(self):
        GlitchPixel.objects.create(counter=self.counter, x=9, y=2)
        GlitchPixel.objects.create(counter=self.counter, x=3, y=5)
        # Inactive pixels, and pixels of another panel, stay out of the payload.
        GlitchPixel.objects.create(counter=self.counter, x=1, y=1, is_active=False)
        GlitchPixel.objects.create(counter=self.other, x=7, y=7)

        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertEqual(payload['glitch'], [[9, 2], [3, 5]])

    def test_global_glitch_pixels_apply_to_every_counter(self):
        GlitchPixel.objects.create(counter=None, x=0, y=0)

        first = self.client.get(f'/display/api/counter/{self.counter.id}/').json()
        second = self.client.get(f'/display/api/counter/{self.other.id}/').json()

        self.assertEqual(first['glitch'], [[0, 0]])
        self.assertEqual(second['glitch'], [[0, 0]])

    def test_glitch_is_an_empty_list_when_nothing_is_masked(self):
        payload = self.client.get(f'/display/api/counter/{self.counter.id}/').json()

        self.assertEqual(payload['glitch'], [])


class DisplayStationMatchingTests(TestCase):
    """Station rows are matched by counter name, and stay fixed when missing."""

    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A')

    def make_call(self, number, counter):
        ticket = Ticket.objects.create(
            service=self.service,
            ticket_number=number,
            number=int(number.lstrip('A')),
            status=Ticket.Status.CALLED,
            current_counter=counter,
        )
        return TicketCall.objects.create(ticket=ticket, counter=counter)

    def test_rows_render_without_any_counters(self):
        state = self.client.get('/display/').context['state']

        self.assertEqual(state['cash']['ticket_number'], '---')
        self.assertEqual(len(state['stations']), 3)

    def test_one_counter_is_not_used_for_two_slots(self):
        counter = Counter.objects.create(name='Cash Blood Desk')
        self.make_call('A001', counter)

        state = self.client.get('/display/').context['state']

        self.assertEqual(state['cash']['ticket_number'], 'A001')
        self.assertEqual(
            [row['ticket_number'] for row in state['stations']],
            ['---', '---', '---'],
        )
