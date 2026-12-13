import asyncio
import json

from channels.db import database_sync_to_async
from channels.generic.websocket import AsyncWebsocketConsumer

from core.audio_player import announce

from . import actions


class DashboardConsumer(AsyncWebsocketConsumer):
    """WebSocket for counter user dashboards.

    Every mutation is written through :mod:`core.queueing` (via
    :mod:`counter.actions`) and then broadcast to the display board and to *all*
    dashboards.  The dashboard that triggered the action also receives the
    event, but it simply refetches its state, so there is no risk of optimistic
    UI drift.  When an action is rejected the station gets an ``action_error``
    reply instead of silence.
    """

    async def connect(self):
        self.counter_id = self.scope['url_route']['kwargs'].get('counter_id')
        self.group_name = f'dashboard_{self.counter_id}'

        await self.channel_layer.group_add(self.group_name, self.channel_name)
        await self.channel_layer.group_add('all_dashboards', self.channel_name)
        await self.accept()

    async def disconnect(self, close_code):
        await self.channel_layer.group_discard(self.group_name, self.channel_name)
        await self.channel_layer.group_discard('all_dashboards', self.channel_name)

    async def receive(self, text_data):
        try:
            data = json.loads(text_data)
        except json.JSONDecodeError:
            return

        action = data.get('action')
        if action not in actions.HANDLERS:
            return

        # The socket's counter is authoritative: a station only ever acts on its
        # own queue, whatever the page puts in the payload.
        counter = await self._counter(self.counter_id)
        if counter is None:
            await self._reply(actions.error_payload(action, 'not_found'))
            return

        payloads, announcements, error = await perform_async(action, counter, data)
        if error is not None:
            await self._reply(error)

        for payload in payloads:
            await self._broadcast(payload)

        for ticket_number, counter_name in announcements:
            await self._trigger_audio(ticket_number, counter_name)

    async def _reply(self, payload):
        await self.send(text_data=json.dumps(payload))

    async def _broadcast(self, payload):
        for group, message in actions.broadcast_messages(payload):
            await self.channel_layer.group_send(group, message)

    async def ticket_update(self, event):
        await self.send(text_data=json.dumps(event['data']))

    async def ticket_created(self, event):
        await self.send(text_data=json.dumps(event['data']))

    async def display_update(self, event):
        await self.send(text_data=json.dumps(event['data']))

    async def _trigger_audio(self, ticket_number, counter_name):
        # Fire-and-forget server-side playback (runs in a thread)
        asyncio.get_running_loop().run_in_executor(
            None, announce, ticket_number, counter_name
        )

    @database_sync_to_async
    def _counter(self, counter_id):
        from core.models import Counter

        return Counter.objects.filter(id=counter_id, is_active=True).first()


# The queue rules are shared with the HTTP fallback (``counter.views``).
perform_async = database_sync_to_async(actions.perform)


class DisplayConsumer(AsyncWebsocketConsumer):
    """WebSocket for the full display board"""

    async def connect(self):
        self.group_name = 'display_board'
        await self.channel_layer.group_add(self.group_name, self.channel_name)
        await self.accept()

    async def disconnect(self, close_code):
        await self.channel_layer.group_discard(self.group_name, self.channel_name)

    async def new_call(self, event):
        await self.send(text_data=json.dumps(event['data']))

    async def ticket_update(self, event):
        await self.send(text_data=json.dumps(event['data']))


class SingleCounterConsumer(AsyncWebsocketConsumer):
    """WebSocket for single counter display"""

    async def connect(self):
        self.counter_id = self.scope['url_route']['kwargs'].get('counter_id')
        self.group_name = f'counter_display_{self.counter_id}'

        await self.channel_layer.group_add(self.group_name, self.channel_name)
        # Also listen to display_board for calls to this counter
        await self.channel_layer.group_add('display_board', self.channel_name)
        await self.accept()

    async def disconnect(self, close_code):
        await self.channel_layer.group_discard(self.group_name, self.channel_name)
        await self.channel_layer.group_discard('display_board', self.channel_name)

    def _is_mine(self, data):
        return str(data.get('counter_id')) == str(self.counter_id)

    async def new_call(self, event):
        data = event['data']
        if self._is_mine(data):
            await self.send(text_data=json.dumps(data))

    async def ticket_update(self, event):
        data = event['data']
        if self._is_mine(data) or data.get('type') == 'ticket_cancelled':
            await self.send(text_data=json.dumps(data))
