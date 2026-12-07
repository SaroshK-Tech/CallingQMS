from django.db import migrations, models


class Migration(migrations.Migration):

    dependencies = [
        ('core', '0007_service_display_name'),
    ]

    operations = [
        migrations.AddField(
            model_name='counter',
            name='display_slot',
            field=models.CharField(
                choices=[
                    ('AUTO', 'Auto (match by name)'),
                    ('CASH', 'Cash counter (feature card)'),
                    ('BLOOD', 'Blood Collection row'),
                    ('XRAY', 'X-ray row'),
                    ('PHYSICAL', 'Physical Examination row'),
                ],
                default='AUTO',
                help_text=(
                    'Where this counter appears on the full display board. Auto uses the '
                    'name as before; pick a slot explicitly if you rename the counter.'
                ),
                max_length=12,
            ),
        ),
    ]
