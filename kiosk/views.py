import json
import re
from io import BytesIO

import qrcode
from django.http import Http404, HttpResponse, JsonResponse
from django.shortcuts import render
from django.urls import reverse
from django.views.decorators.csrf import csrf_exempt
from django.utils import timezone
from asgiref.sync import async_to_sync
from channels.layers import get_channel_layer
from core.models import Service, Ticket


def kiosk_screen(request):
    services = Service.objects.filter(is_active=True)
    return render(request, 'kiosk/kiosk.html', {
        'services': services,
    })


def kiosk_services(request):
    """Category list + branding for the standalone kiosk dispenser app.

    The native ``kiosk_app`` EXE polls this endpoint instead of scraping the
    HTML page, and posts to :func:`generate_ticket` to dispense a ticket.
    """
    services = Service.objects.filter(is_active=True).order_by('prefix')
    return JsonResponse({
        'brand': 'AlgoriSync',
        'title': 'Electronic Queue Management System',
        'subtitle': 'Take your ticket',
        'footer': 'Powered by AlgoriSync',
        'server_time': timezone.localtime().strftime('%Y-%m-%d %H:%M:%S'),
        'services': [
            {
                'id': service.id,
                'name': service.name,
                'label': service.button_label,
                'prefix': service.prefix,
            }
            for service in services
        ],
    })


@csrf_exempt
def generate_ticket(request):
    if request.method != 'POST':
        return JsonResponse({'error': 'Method not allowed'}, status=405)
    
    try:
        data = json.loads(request.body)
        service_id = data.get('service_id')
    except json.JSONDecodeError:
        return JsonResponse({'error': 'Invalid JSON'}, status=400)

    # Auto-select first service if not provided
    if not service_id:
        service = Service.objects.filter(is_active=True).first()
        if not service:
            return JsonResponse({'error': 'No active service found'}, status=404)
    else:
        try:
            service = Service.objects.get(id=service_id, is_active=True)
        except Service.DoesNotExist:
            return JsonResponse({'error': 'Service not found'}, status=404)

    ticket = Ticket(service=service)
    ticket.save()

    # Notify all counter dashboards in real time so waiting lists update live
    channel_layer = get_channel_layer()
    if channel_layer is not None:
        async_to_sync(channel_layer.group_send)(
            'all_dashboards',
            {
                'type': 'ticket_created',
                'data': {
                    'type': 'ticket_created',
                    'ticket_id': ticket.id,
                    'ticket_number': ticket.ticket_number,
                    'service': service.name,
                    'service_id': service.id,
                    'created_at': timezone.localtime(ticket.created_at).strftime('%H:%M:%S'),
                },
            }
        )

    return JsonResponse({
        'ticket_number': ticket.ticket_number,
        'service': service.name,
        'created_at': timezone.localtime(ticket.created_at).strftime('%Y-%m-%d %H:%M:%S'),
        'feedback_url': request.build_absolute_uri(
            reverse('public_feedback', args=[ticket.ticket_number])
        ),
        'qr_payload': ticket.qr_payload,
        'qr_url': request.build_absolute_uri(
            reverse('ticket_qr', args=[ticket.ticket_number])
        ),
    })


def ticket_qr(request, ticket_number):
    """PNG QR code for the receipt: ``DDMMYY`` + the day's 4-digit serial.

    The kiosk EXE has no QR library (``build.bat`` uses bare ``csc.exe``), so the
    image is generated here and downloaded by the kiosk after dispensing.
    """
    ticket = Ticket.by_ticket_number(ticket_number)
    if ticket is None:
        raise Http404('No ticket with that number.')
    return _qr_png_response(ticket.qr_payload)


def sample_qr(request, payload):
    """PNG QR for a 10-digit payload, used by the kiosk's test print/diagnose.

    Only the receipt-code format (``DDMMYY`` + serial) is accepted, so this
    cannot be abused to render arbitrary text.  It exists so the test receipt
    and ``receipt_preview.png`` show the same QR block as a real ticket.
    """
    if not re.fullmatch(r'\d{10}', payload):
        raise Http404('Not a receipt QR payload.')
    return _qr_png_response(payload)


def _qr_png_response(payload):
    image = qrcode.make(payload, box_size=8, border=2)
    buffer = BytesIO()
    image.save(buffer, format='PNG')
    response = HttpResponse(buffer.getvalue(), content_type='image/png')
    response['Cache-Control'] = 'no-store'
    return response
