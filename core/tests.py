import os

from django.test import SimpleTestCase, TestCase
from django.urls import reverse
from django.utils import timezone

from core.audio_player import _build_file_list
from core.models import Counter, Feedback, Service, Ticket, TicketCall
from core.number_words import english_tokens, number_tokens, urdu_tokens


class NumberWordTests(SimpleTestCase):
    def test_english_whole_number(self):
        self.assertEqual(english_tokens(321), ['3', '100', 'and', '20', '1'])
        self.assertEqual(english_tokens(12), ['12'])
        self.assertEqual(english_tokens(100), ['1', '100'])
        self.assertEqual(english_tokens(101), ['1', '100', 'and', '1'])
        self.assertEqual(english_tokens(1000), ['1', '1000'])
        self.assertEqual(english_tokens(1234), ['1', '1000', '2', '100', 'and', '30', '4'])
        self.assertEqual(english_tokens(0), ['0'])

    def test_urdu_whole_number(self):
        self.assertEqual(urdu_tokens(321), ['3', '100', '21'])
        self.assertEqual(urdu_tokens(12), ['12'])
        self.assertEqual(urdu_tokens(99), ['99'])
        self.assertEqual(urdu_tokens(100), ['1', '100'])
        self.assertEqual(urdu_tokens(1000), ['1', '1000'])
        self.assertEqual(urdu_tokens(0), ['0'])

    def test_number_tokens_picks_language(self):
        self.assertEqual(number_tokens(321, 'en'), english_tokens(321))
        self.assertEqual(number_tokens(321, 'ur'), urdu_tokens(321))


class AnnouncementFileTests(SimpleTestCase):
    def test_announcement_uses_word_clips_not_digits(self):
        files = [os.path.basename(f) for f in _build_file_list('A321', 'Cash Counter', 'en')]

        self.assertEqual(files[:7], [
            'en_ticket.mp3',
            'en_A.mp3',
            'en_n_3.mp3',
            'en_n_100.mp3',
            'en_n_and.mp3',
            'en_n_20.mp3',
            'en_n_1.mp3',
        ])
        self.assertEqual(files[7:], [
            'en_please_proceed_to.mp3',
            'en_counter_cash_counter.mp3',
        ])

    def test_urdu_announcement_uses_urdu_word_clips(self):
        files = [os.path.basename(f) for f in _build_file_list('A321', 'Cash Counter', 'ur')]

        self.assertEqual(files[:6], [
            'ur_ticket.mp3',
            'ur_A.mp3',
            'ur_n_3.mp3',
            'ur_n_100.mp3',
            'ur_n_21.mp3',
            'ur_please_proceed_to.mp3',
        ])


class AudioFileExistenceTests(TestCase):
    def test_all_number_words_have_clips(self):
        """Guards against forgetting to run ``python generate_audio.py``."""
        from core.number_words import EN_WORDS, UR_WORDS

        audio_dir = os.path.join(os.path.dirname(os.path.dirname(__file__)), 'static', 'audio')
        missing = []
        for lang, words in (('en', EN_WORDS), ('ur', UR_WORDS)):
            for token in words:
                path = os.path.join(audio_dir, f'{lang}_n_{token}.mp3')
                if not os.path.exists(path):
                    missing.append(os.path.basename(path))
        self.assertEqual(missing, [])


class FeedbackTerminalTests(TestCase):
    """QR scanner terminal: scan the receipt code, tap one of five faces."""

    def setUp(self):
        self.service = Service.objects.create(
            name='General', prefix='A', is_usual=True
        )
        self.counter = Counter.objects.create(name='Cash', display_name='Cash')
        self.ticket = Ticket.objects.create(service=self.service, number=1)

    def scan_url(self):
        return reverse('feedback_scan')

    def test_screen_route_shows_the_scanner(self):
        response = self.client.get(reverse('feedback_screen'))

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, 'Scanner ready')

    def test_feedback_root_also_opens_the_scanner(self):
        response = self.client.get('/feedback/')

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, 'Scanner ready')

    def test_qr_payload_resolves_to_the_ticket(self):
        response = self.client.get(self.scan_url(), {'code': self.ticket.qr_payload})

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, self.ticket.ticket_number)
        self.assertContains(response, 'Excellent')

    def test_ticket_number_also_works(self):
        response = self.client.get(
            self.scan_url(), {'code': self.ticket.ticket_number.lower()}
        )

        self.assertContains(response, self.ticket.ticket_number)

    def test_unknown_qr_code_shows_not_found(self):
        response = self.client.get(self.scan_url(), {'code': '9999999999'})

        self.assertContains(response, 'Ticket not recognised')

    def test_rating_is_saved_with_the_counter(self):
        TicketCall.objects.create(
            ticket=self.ticket,
            counter=self.counter,
            served=True,
            served_at=timezone.now(),
            duration_seconds=30,
        )

        response = self.client.post(self.scan_url(), {
            'code': self.ticket.qr_payload,
            'rating': '5',
        })

        self.assertEqual(response.status_code, 302)
        feedback = Feedback.objects.get(ticket=self.ticket)
        self.assertEqual(feedback.rating, 5)
        self.assertEqual(feedback.counter, self.counter)
        self.assertEqual(feedback.source, Feedback.Source.PUBLIC)

    def test_tapping_again_updates_the_rating(self):
        Feedback.objects.create(
            ticket=self.ticket, rating=2, source=Feedback.Source.PUBLIC
        )

        self.client.post(self.scan_url(), {
            'code': self.ticket.qr_payload,
            'rating': '4',
        })

        self.assertEqual(Feedback.objects.get(ticket=self.ticket).rating, 4)
        self.assertEqual(Feedback.objects.filter(ticket=self.ticket).count(), 1)

    def test_invalid_rating_is_rejected(self):
        response = self.client.post(self.scan_url(), {
            'code': self.ticket.qr_payload,
            'rating': '9',
        })

        self.assertEqual(response.status_code, 200)
        self.assertContains(response, 'Please tap one of the five faces.')
        self.assertFalse(Feedback.objects.filter(ticket=self.ticket).exists())

    def test_emoji_rating_keeps_an_existing_comment(self):
        Feedback.objects.create(
            ticket=self.ticket,
            rating=3,
            comment='Helpful staff',
            source=Feedback.Source.COUNTER,
        )

        self.client.post(self.scan_url(), {
            'code': self.ticket.qr_payload,
            'rating': '4',
        })

        feedback = Feedback.objects.get(ticket=self.ticket)
        self.assertEqual(feedback.rating, 4)
        self.assertEqual(feedback.comment, 'Helpful staff')

    def test_done_state_is_shown_after_redirect(self):
        Feedback.objects.create(
            ticket=self.ticket, rating=5, source=Feedback.Source.PUBLIC
        )

        response = self.client.get(self.scan_url(), {
            'code': self.ticket.qr_payload,
            'done': '1',
        })

        self.assertContains(response, 'Thank you!')
        self.assertContains(response, '5 / 5')


class TicketQrLookupTests(TestCase):
    def setUp(self):
        self.service = Service.objects.create(name='General', prefix='A')

    def test_daily_serial_resolves_to_the_right_ticket(self):
        first = Ticket.objects.create(service=self.service, number=1)
        second = Ticket.objects.create(service=self.service, number=2)
        third = Ticket.objects.create(service=self.service, number=3)

        self.assertEqual(Ticket.from_qr_code(second.qr_payload).id, second.id)
        self.assertEqual(Ticket.from_qr_code(third.qr_payload).id, third.id)
        self.assertEqual(Ticket.from_qr_code(first.qr_payload).id, first.id)

    def test_malformed_codes_return_none(self):
        self.assertIsNone(Ticket.from_qr_code(''))
        self.assertIsNone(Ticket.from_qr_code('A001'))
        self.assertIsNone(Ticket.from_qr_code('131226'))
        self.assertIsNone(Ticket.from_qr_code('9999999999'))

    def test_serial_past_the_day_range_returns_none(self):
        Ticket.objects.create(service=self.service, number=1)

        day = timezone.localdate().strftime('%d%m%y')
        self.assertIsNone(Ticket.from_qr_code(day + '0099'))
