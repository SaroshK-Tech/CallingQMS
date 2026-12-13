from django.urls import path
from . import views

urlpatterns = [
    path('login/', views.login_view, name='login'),
    path('logout/', views.logout_view, name='logout'),
    path('staff/', views.staff_dashboard, name='staff_dashboard'),
    path('', views.dashboard_view, name='dashboard'),
]
