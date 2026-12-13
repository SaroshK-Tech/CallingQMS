from django.urls import path
from . import views

urlpatterns = [
    path('', views.kiosk_screen, name='kiosk'),
    path('api/services/', views.kiosk_services, name='kiosk_services'),
    path('api/generate/', views.generate_ticket, name='generate_ticket'),
    path('api/ticket/<str:ticket_number>/qr.png', views.ticket_qr, name='ticket_qr'),
    path('api/qr/<str:payload>.png', views.sample_qr, name='sample_qr'),
]
