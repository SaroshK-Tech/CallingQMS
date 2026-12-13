import json

from django.test import TestCase
from django.urls import reverse
from django.utils import timezone

from core.models import Service, Ticket


class KioskServicesApiTests(TestCase):
    """JSON feed consumed by the standalone kiosk dispenser EXE."""

    def test_lists_only_active_services(self):
        Service.objects.create(name='General', prefix='A')
        Service.objects.create(name='VIP', prefix='B', is_active=False)

        response = self.client.get(reverse('kiosk_services'))

        self.assertEqual(response.status_code, 200)
        data = response.json()
        self.assertEqual([item['prefix'] for item in data['services']], ['A'])
        self.assertEqual(data['services'][0]['name'], 'General')
        self.assertIn('brand', data)
        self.assertIn('title', data)
        self.assertIn('server_time', data)

    def test_services_are_ordered_by_prefix(self):
        Service.objects.create(name='Zebra', prefix='Z')
        Service.objects.create(name='Alpha', prefix='A')
        Service.objects.create(name='Bravo', prefix='B')

        data = self.client.get(reverse('kiosk_services')).json()

        self.assertEqual([item['prefix'] for item in data['services']], ['A', 'B', 'Z'])

    def test_label_defaults_to_category_name(self):
        Service.objects.create(name='General', prefix='A')

        service = self.client.get(reverse('kiosk_services')).json()['services'][0]

        self.assertEqual(service['label'], 'General')

    def test_label_uses_display_name_when_set(self):
        Service.objects.create(name='General OPD', display_name='General', prefix='A')

        service = self.client.get(reverse('kiosk_services')).json()['services'][0]

        self.assertEqual(service['label'], 'General')
        self.assertEqual(service['name'], 'General OPD')


class KioskScreenTests(TestCase):
    """The kiosk buttons show the category name, never the serial prefix."""

    def test_button_shows_category_name_not_prefix(self):
        Service.objects.create(name='General', display_name='General OPD', prefix='9')

        response = self.client.get(reverse('kiosk'))

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, 'kiosk-category-name')
        self.assertContains(response, '>General OPD<')
        self.assertNotContains(response, 'kiosk-category-prefix')

    def test_button_falls_back_to_name_when_display_name_is_blank(self):
        Service.objects.create(name='Blood Collection', display_name='', prefix='B')

        response = self.client.get(reverse('kiosk'))

        self.assertContains(response, '>Blood Collection<')


class GenerateTicketApiTests(TestCase):
    def test_generate_ticket_returns_number_and_feedback_url(self):
        service = Service.objects.create(name='General', prefix='A')

        response = self.client.post(
            reverse('generate_ticket'),
            data=json.dumps({'service_id': service.id}),
            content_type='application/json',
        )

        self.assertEqual(response.status_code, 200)
        data = response.json()
        self.assertEqual(data['ticket_number'], 'A001')
        self.assertEqual(data['service'], 'General')
        self.assertTrue(data['feedback_url'].endswith('/feedback/A001/'))
        self.assertEqual(Ticket.objects.count(), 1)

    def test_generate_ticket_falls_back_to_first_active_service(self):
        Service.objects.create(name='General', prefix='A')

        response = self.client.post(
            reverse('generate_ticket'),
            data=json.dumps({}),
            content_type='application/json',
        )

        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.json()['ticket_number'], 'A001')

    def test_generate_ticket_rejects_unknown_service(self):
        response = self.client.post(
            reverse('generate_ticket'),
            data=json.dumps({'service_id': 999}),
            content_type='application/json',
        )

        self.assertEqual(response.status_code, 404)


class TicketQrTests(TestCase):
    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A')

    def generate(self):
        return self.client.post(
            reverse('generate_ticket'),
            data=json.dumps({'service_id': self.service.id}),
            content_type='application/json',
        ).json()

    def test_generate_ticket_returns_the_qr_payload_and_url(self):
        data = self.generate()

        today = timezone.localdate().strftime('%d%m%y')
        self.assertEqual(data['qr_payload'], today + '0001')
        self.assertTrue(data['qr_url'].endswith('/qr.png'))

    def test_qr_payload_uses_a_daily_serial(self):
        first = self.generate()
        second = self.generate()

        today = timezone.localdate().strftime('%d%m%y')
        self.assertEqual(first['qr_payload'], today + '0001')
        self.assertEqual(second['qr_payload'], today + '0002')

    def test_qr_endpoint_returns_a_png(self):
        data = self.generate()

        response = self.client.get(
            reverse('ticket_qr', args=[data['ticket_number']])
        )

        self.assertEqual(response.status_code, 200)
        self.assertEqual(response['Content-Type'], 'image/png')
        self.assertTrue(response.content.startswith(b'\x89PNG\r\n\x1a\n'))

    def test_qr_payload_is_ten_characters(self):
        data = self.generate()

        self.assertEqual(len(data['qr_payload']), 10)

    def test_sample_qr_endpoint_renders_a_payload(self):
        payload = timezone.localdate().strftime('%d%m%y') + '0001'

        response = self.client.get(reverse('sample_qr', args=[payload]))

        self.assertEqual(response.status_code, 200)
        self.assertEqual(response['Content-Type'], 'image/png')
        self.assertTrue(response.content.startswith(b'\x89PNG\r\n\x1a\n'))

    def test_sample_qr_endpoint_rejects_arbitrary_text(self):
        response = self.client.get(reverse('sample_qr', args=['hello']))

        self.assertEqual(response.status_code, 404)
