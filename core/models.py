import re
import string
from datetime import datetime, time as dt_time, timedelta
from django.db import models
from django.contrib.auth.models import User
from django.utils import timezone


class Service(models.Model):
    name = models.CharField(max_length=100)
    display_name = models.CharField(
        max_length=100,
        blank=True,
        help_text=(
            "Name printed on the kiosk button. Leave blank to use the category "
            "name. The prefix is only used to build ticket numbers."
        ),
    )
    prefix = models.CharField(max_length=2, unique=True, help_text="1-2 letter prefix like A, B, VIP")
    is_usual = models.BooleanField(
        default=False,
        help_text=(
            "Usual queue. Tickets can be called from every active counter. "
            "When unchecked, the category only appears at the counters assigned "
            "below (exceptional category)."
        ),
    )
    is_active = models.BooleanField(default=True)
    created_at = models.DateTimeField(auto_now_add=True)

    class Meta:
        ordering = ['prefix']

    def __str__(self):
        return f"{self.name} ({self.prefix})"

    @property
    def button_label(self):
        """Text shown on the kiosk buttons (never the serial prefix)."""
        return (self.display_name or "").strip() or self.name

    def next_ticket_number(self):
        today = timezone.localdate()
        last = (
            Ticket.objects
            .filter(service=self, created_at__date=today)
            .order_by('-number')
            .first()
        )
        return (last.number + 1) if last else 1

    def generate_ticket_number(self):
        num = self.next_ticket_number()
        return f"{self.prefix}{num:03d}"


class Counter(models.Model):
    class DisplaySlot(models.TextChoices):
        AUTO = 'AUTO', 'Auto (match by name)'
        CASH = 'CASH', 'Cash counter (feature card)'
        BLOOD = 'BLOOD', 'Blood Collection row'
        XRAY = 'XRAY', 'X-ray row'
        PHYSICAL = 'PHYSICAL', 'Physical Examination row'

    name = models.CharField(max_length=50, unique=True)
    display_name = models.CharField(max_length=50, blank=True)
    display_slot = models.CharField(
        max_length=12,
        choices=DisplaySlot.choices,
        default=DisplaySlot.AUTO,
        help_text=(
            "Where this counter appears on the full display board. Auto uses the "
            "name as before; pick a slot explicitly if you rename the counter."
        ),
    )
    is_active = models.BooleanField(default=True)
    is_main = models.BooleanField(
        default=False,
        help_text=(
            "Main counter (cash). Tickets of usual categories stay here until "
            "Done & Next confirms them, then appear at every other counter. "
            "Only the main counter gets the Terminate button."
        ),
    )
    services = models.ManyToManyField(Service, through='CounterService')

    class Meta:
        ordering = ['name']

    def __str__(self):
        return self.display_name or self.name


class CounterService(models.Model):
    counter = models.ForeignKey(Counter, on_delete=models.CASCADE)
    service = models.ForeignKey(Service, on_delete=models.CASCADE)
    sequence = models.PositiveIntegerField(default=1, help_text="Order in the service path")

    class Meta:
        ordering = ['sequence']
        unique_together = ['counter', 'service']

    def __str__(self):
        return f"{self.counter} - {self.service} (seq {self.sequence})"


class CounterUser(models.Model):
    user = models.OneToOneField(User, on_delete=models.CASCADE, related_name='counter_profile')
    counter = models.ForeignKey(Counter, on_delete=models.CASCADE, related_name='users')

    def __str__(self):
        return f"{self.user.username} @ {self.counter}"


class Ticket(models.Model):
    class Status(models.TextChoices):
        WAITING = 'WAITING', 'Waiting'
        CALLED = 'CALLED', 'Called'
        IN_PROGRESS = 'IN_PROGRESS', 'In Progress'
        ON_HOLD = 'ON_HOLD', 'On Hold'
        NO_SHOW = 'NO_SHOW', 'No Show'
        COMPLETED = 'COMPLETED', 'Completed'
        CANCELLED = 'CANCELLED', 'Cancelled'

    service = models.ForeignKey(Service, on_delete=models.CASCADE)
    ticket_number = models.CharField(max_length=10)
    number = models.PositiveIntegerField()
    status = models.CharField(max_length=20, choices=Status.choices, default=Status.WAITING)
    current_counter = models.ForeignKey(Counter, null=True, blank=True, on_delete=models.SET_NULL)
    no_show_count = models.PositiveIntegerField(
        default=0,
        help_text="How many times the client did not appear when called",
    )
    created_at = models.DateTimeField(auto_now_add=True)
    called_at = models.DateTimeField(null=True, blank=True)
    completed_at = models.DateTimeField(null=True, blank=True)

    class Meta:
        ordering = ['-created_at']

    def __str__(self):
        return self.ticket_number

    def save(self, *args, **kwargs):
        if not self.ticket_number and self.service:
            self.ticket_number = self.service.generate_ticket_number()
            self.number = self.service.next_ticket_number()
        super().save(*args, **kwargs)

    @property
    def qr_payload(self):
        """Code printed in the receipt QR: ``DDMMYY`` + the day's 4-digit serial.

        The serial is the ticket's position among today's tickets (oldest
        first), so it stays stable and is not tied to the category prefix.
        Example: the 3rd ticket on 13 Dec 2026 is ``1312260003``.
        """
        when = self.created_at or timezone.now()
        day = timezone.localtime(when).date()
        start = timezone.make_aware(datetime.combine(day, dt_time.min))
        end = start + timedelta(days=1)
        same_day = Ticket.objects.filter(
            created_at__gte=start, created_at__lt=end,
        )
        if self.pk is None:
            serial = same_day.count() + 1
        else:
            serial = same_day.filter(id__lte=self.pk).count()
        return f'{day:%d%m%y}{serial:04d}'

    @classmethod
    def from_qr_code(cls, code):
        """Resolve a receipt QR code (``DDMMYY`` + serial) back to its ticket.

        Returns ``None`` when the code is malformed, belongs to another day or
        points past that day's ticket range.  Used by the feedback terminal's
        QR scanner, so the QR never has to duplicate ``ticket_number``.
        """
        code = (code or '').strip()
        if not re.fullmatch(r'\d{10}', code):
            return None
        try:
            day = datetime.strptime(code[:6], '%d%m%y').date()
        except ValueError:
            return None
        serial = int(code[6:])
        if serial < 1:
            return None

        start = timezone.make_aware(datetime.combine(day, dt_time.min))
        end = start + timedelta(days=1)
        return (
            cls.objects
            .select_related('service', 'current_counter')
            .filter(created_at__gte=start, created_at__lt=end)
            .order_by('id')[serial - 1:serial]
            .first()
        )

    @classmethod
    def by_ticket_number(cls, ticket_number):
        """Resolve a printed ``{prefix}{NNN}`` number, preferring today's ticket.

        ``Service.next_ticket_number()`` restarts at 1 every day, so the same
        number exists once per day and looking it up by number alone raises
        ``MultipleObjectsReturned``.  The kiosk QR, the feedback page and manual
        calls all mean the current visit, so today's ticket wins and the newest
        one is the fallback.
        """
        tickets = (
            cls.objects
            .select_related('service', 'current_counter')
            .filter(ticket_number__iexact=ticket_number)
            .order_by('-id')
        )
        today = timezone.localdate()
        start = timezone.make_aware(datetime.combine(today, dt_time.min))
        end = start + timedelta(days=1)
        return (
            tickets.filter(created_at__gte=start, created_at__lt=end).first()
            or tickets.first()
        )


class TicketCall(models.Model):
    ticket = models.ForeignKey(Ticket, on_delete=models.CASCADE, related_name='calls')
    counter = models.ForeignKey(Counter, on_delete=models.CASCADE)
    called_at = models.DateTimeField(auto_now_add=True)
    recalled = models.BooleanField(default=False)
    recall_count = models.PositiveIntegerField(default=0)
    served = models.BooleanField(default=False, help_text="True when this counter finished (Done) the ticket")
    served_at = models.DateTimeField(null=True, blank=True)
    duration_seconds = models.PositiveIntegerField(
        default=0,
        help_text="Seconds the client spent at the station",
    )
    held = models.BooleanField(
        default=False,
        help_text="True while the client is parked at this counter (Hold)",
    )
    held_at = models.DateTimeField(
        null=True,
        blank=True,
        help_text="When the current hold started",
    )
    held_seconds = models.PositiveIntegerField(
        default=0,
        help_text="Total hold time, excluded from the station duration",
    )
    no_show = models.BooleanField(
        default=False,
        help_text="True when the client did not appear and the ticket was returned to the queue",
    )
    cancelled = models.BooleanField(
        default=False,
        help_text="True when the main counter terminated the client (ticket cancelled)",
    )

    class Meta:
        ordering = ['-called_at']

    def __str__(self):
        return f"{self.ticket} at {self.counter}"


class Feedback(models.Model):
    class Source(models.TextChoices):
        COUNTER = 'COUNTER', 'Counter dashboard'
        PUBLIC = 'PUBLIC', 'Public feedback page'

    ticket = models.OneToOneField(Ticket, on_delete=models.CASCADE, related_name='feedback')
    counter = models.ForeignKey(Counter, null=True, blank=True, on_delete=models.SET_NULL)
    rating = models.PositiveSmallIntegerField(
        choices=[(value, f'{value} star{"s" if value > 1 else ""}') for value in range(1, 6)],
    )
    comment = models.TextField(blank=True)
    source = models.CharField(max_length=10, choices=Source.choices, default=Source.COUNTER)
    created_at = models.DateTimeField(auto_now_add=True)
    updated_at = models.DateTimeField(auto_now=True)

    class Meta:
        ordering = ['-created_at']

    def __str__(self):
        return f"{self.ticket} - {self.rating}/5"


class GlitchPixel(models.Model):
    """A pixel that is kept off on a physical P10 panel.

    Damaged or stuck LEDs show up as a permanent bright dot. Blanking that
    coordinate in every frame hides the defect without touching the rest of the
    panel. Coordinates are 0-based panel pixels (x = column, y = row).
    """

    counter = models.ForeignKey(
        Counter,
        null=True,
        blank=True,
        on_delete=models.CASCADE,
        related_name='glitch_pixels',
        help_text=(
            "Counter whose panel shows the defect. Leave blank to mask the "
            "pixel on every panel."
        ),
    )
    x = models.PositiveSmallIntegerField(help_text="Column, 0 = left edge")
    y = models.PositiveSmallIntegerField(help_text="Row, 0 = top edge")
    is_active = models.BooleanField(default=True)
    note = models.CharField(max_length=100, blank=True, help_text="Optional remark")

    class Meta:
        ordering = ['counter_id', 'y', 'x']
        unique_together = ['counter', 'x', 'y']
        verbose_name = 'glitch pixel'
        verbose_name_plural = 'glitch pixels'

    def __str__(self):
        target = (self.counter.display_name or self.counter.name) if self.counter else 'all panels'
        return f"({self.x}, {self.y}) on {target}"


class Advertisement(models.Model):
    title = models.CharField(max_length=200)
    image = models.ImageField(upload_to='ads/', null=True, blank=True)
    video = models.FileField(upload_to='ads/', null=True, blank=True)
    is_active = models.BooleanField(default=True)
    order = models.PositiveIntegerField(default=0)
    created_at = models.DateTimeField(auto_now_add=True)

    class Meta:
        ordering = ['order', '-created_at']

    def __str__(self):
        return self.title
