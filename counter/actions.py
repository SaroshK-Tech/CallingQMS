"""Dashboard actions shared by the WebSocket consumer and the HTTP fallback.

Both transports must behave identically: the same queue rules run and the same
payloads come back, so a station whose browser cannot keep a WebSocket open
(proxy, blocked port, sleeping tab, …) still calls tickets exactly like one that
can.  Every action also reports *why* it failed, because a silently dropped
click looks like a broken page to the operator.
"""
from core import queueing
from core.models import Ticket

# Reasons returned by :mod:`core.queueing` plus a few transport-level ones.
REASON_MESSAGES = {
    'not_found': 'That ticket no longer exists — refresh the page.',
    'not_allowed': 'This category is not served at your counter.',
    'closed': 'That ticket has already been cancelled.',
    'not_today': "Only today's tickets can be called.",
    'not_confirmed': 'Usual tickets are released by the Cash counter first.',
    'already': 'That client is already at your counter.',
    'gone': 'That client is no longer at your counter — refresh the page.',
    'empty': 'No clients are waiting.',
    'forbidden': 'Only the Cash counter can terminate a ticket.',
    'manual': 'Enter the ticket number shown on the client receipt.',
    'unknown': 'Unknown action — refresh the page.',
}

# Ticket-independent action, so it needs no ``ticket_id`` in the payload.
NO_TICKET_ACTIONS = ('next_ticket',)

# Actions that identify the ticket by its printed number instead of its id.
TICKET_NUMBER_ACTIONS = ('manual_call',)


def error_payload(action, reason):
    """Reply sent back to the operator when an action cannot be applied."""
    return {
        'type': 'action_error',
        'action': action,
        'reason': reason,
        'message': REASON_MESSAGES.get(reason, 'The action could not be completed.'),
    }


def broadcast_messages(payload):
    """Channel-layer messages that announce ``payload`` to every screen."""
    return [
        (
            'display_board',
            {
                'type': 'new_call' if payload['type'] == 'ticket_called' else 'ticket_update',
                'data': payload,
            },
        ),
        ('all_dashboards', {'type': 'ticket_update', 'data': payload}),
    ]


def _announcement(payload):
    """``(ticket_number, counter_name)`` for the server-side audio player."""
    return payload['ticket_number'], payload['counter_name']


def _call(action, counter, ticket):
    call, reason = queueing.start_call(counter, ticket)
    if call is None:
        return [], [], error_payload(action, reason)
    event = 'ticket_recalled' if reason == 'already' else 'ticket_called'
    payload = queueing.call_payload(call, event)
    announcements = [_announcement(payload)] if event == 'ticket_called' else []
    return [payload], announcements, None


def _recall(action, counter, ticket):
    call = queueing.recall_call(counter, ticket)
    if call is None:
        return [], [], error_payload(action, 'gone')
    payload = queueing.call_payload(call, 'ticket_recalled')
    return [payload], [_announcement(payload)], None


def _done(action, counter, ticket):
    call = queueing.finish_call(counter, ticket)
    if call is None:
        return [], [], error_payload(action, 'gone')
    return [queueing.call_payload(call, 'ticket_served')], [], None


def _done_next(action, counter, ticket):
    finished, called = queueing.done_and_next(counter, ticket)
    if finished is None:
        return [], [], error_payload(action, 'gone')

    payloads = [queueing.call_payload(finished, 'ticket_served')]
    announcements = []
    if called is not None:
        payload = queueing.call_payload(called, 'ticket_called')
        payloads.append(payload)
        announcements.append(_announcement(payload))
    return payloads, announcements, None


def _no_show(action, counter, ticket):
    call = queueing.mark_no_show(counter, ticket)
    if call is None:
        return [], [], error_payload(action, 'gone')
    return [queueing.call_payload(call, 'ticket_no_show')], [], None


def _hold(action, counter, ticket):
    call = queueing.hold_call(counter, ticket)
    if call is None:
        return [], [], error_payload(action, 'gone')
    return [queueing.call_payload(call, 'ticket_held')], [], None


def _recall_hold(action, counter, ticket):
    call = queueing.recall_held(counter, ticket)
    if call is None:
        return [], [], error_payload(action, 'gone')
    payload = queueing.call_payload(call, 'ticket_recalled')
    return [payload], [_announcement(payload)], None


def _cancel(action, counter, ticket):
    call = queueing.current_call(counter, ticket)
    cancelled = queueing.cancel_ticket(counter, ticket)
    if cancelled is None:
        return [], [], error_payload(action, 'gone')

    if call is not None:
        call.refresh_from_db()
        payload = queueing.call_payload(call, 'ticket_cancelled')
    else:
        payload = {
            'type': 'ticket_cancelled',
            'ticket_id': cancelled.id,
            'ticket_number': cancelled.ticket_number,
            'counter_id': counter.id,
            'counter_name': counter.display_name or counter.name,
            'service': cancelled.service.name,
        }
    return [payload], [], None


def _terminate(action, counter, ticket):
    if not queueing.is_main_counter(counter):
        return [], [], error_payload(action, 'forbidden')

    call = queueing.current_call(counter, ticket)
    terminated = queueing.terminate_ticket(counter, ticket)
    if terminated is None:
        return [], [], error_payload(action, 'gone')

    if call is not None:
        call.refresh_from_db()
        payload = queueing.call_payload(call, 'ticket_cancelled')
    else:
        payload = {
            'type': 'ticket_cancelled',
            'ticket_id': terminated.id,
            'ticket_number': terminated.ticket_number,
            'counter_id': counter.id,
            'counter_name': counter.display_name or counter.name,
            'service': terminated.service.name,
        }
    return [payload], [], None


def _next(action, counter, ticket=None):
    call, reason = queueing.next_ticket(counter)
    if call is None:
        return [], [], error_payload(action, 'empty' if reason is None else reason)
    payload = queueing.call_payload(call, 'ticket_called')
    return [payload], [_announcement(payload)], None


HANDLERS = {
    'call_ticket': _call,
    'recall_ticket': _recall,
    'done_ticket': _done,
    'done_next_ticket': _done_next,
    'no_show_ticket': _no_show,
    'hold_ticket': _hold,
    'recall_hold_ticket': _recall_hold,
    'cancel_ticket': _cancel,
    'manual_call': _call,
    'terminate_ticket': _terminate,
    'next_ticket': _next,
}


def perform(action, counter, data):
    """Apply one dashboard action.

    Returns ``(payloads, announcements, error)``: the channel-layer payloads to
    broadcast, the ``(ticket_number, counter_name)`` pairs to announce, and an
    ``action_error`` payload for the requesting station (``None`` on success).
    """
    handler = HANDLERS.get(action)
    if handler is None:
        return [], [], error_payload(action, 'unknown')

    ticket = None
    if action in TICKET_NUMBER_ACTIONS:
        ticket_number = str(data.get('ticket_number') or '').strip()
        if not ticket_number:
            return [], [], error_payload(action, 'manual')
        ticket = (
            Ticket.objects
            .select_related('service')
            .filter(ticket_number__iexact=ticket_number)
            .order_by('-created_at')
            .first()
        )
        if ticket is None:
            return [], [], error_payload(action, 'not_found')
    elif action not in NO_TICKET_ACTIONS:
        ticket_id = data.get('ticket_id')
        if ticket_id in (None, ''):
            return [], [], error_payload(action, 'not_found')
        try:
            ticket_id = int(ticket_id)
        except (TypeError, ValueError):
            return [], [], error_payload(action, 'not_found')
        ticket = Ticket.objects.select_related('service').filter(id=ticket_id).first()
        if ticket is None:
            return [], [], error_payload(action, 'not_found')

    return handler(action, counter, ticket)
