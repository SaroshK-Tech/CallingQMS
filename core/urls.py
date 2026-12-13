from django.urls import path

from . import views

urlpatterns = [
    # ``/feedback/`` is the scanner terminal (handy bookmark on the display PC).
    path('', views.feedback_screen),
    path('screen/', views.feedback_screen, name='feedback_screen'),
    path('scan/', views.feedback_scan, name='feedback_scan'),
    path('<str:ticket_number>/', views.public_feedback, name='public_feedback'),
]
