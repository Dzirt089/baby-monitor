using System.Globalization;
using Android.App;
using Android.OS;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Platform.Android.Power;

namespace BabyMonitor.App;

/// <summary>
/// Мастер настройки батареи при первом запуске: три шага (батарея, автозагрузка, косвенный
/// запуск OEM). Открывает системные экраны по кнопке и не запрашивает новых разрешений;
/// завершение, пропуск, Back и Up/Home помечают мастер пройденным в
/// <see cref="BatterySetupSettingsStore"/>.
/// </summary>
[Activity(Label = "@string/battery_wizard_title", Exported = false)]
public sealed class BatterySetupActivity : PermissionActivity
{
    private const int TotalSteps = 3;
    private const string StepStateKey = "battery_wizard_step";

    private static readonly int[] StepTitles =
    [
        Resource.String.battery_wizard_step1_title,
        Resource.String.battery_wizard_step2_title,
        Resource.String.battery_wizard_step3_title,
    ];

    private static readonly int[] StepBodies =
    [
        Resource.String.battery_wizard_step1_body,
        Resource.String.battery_wizard_step2_body,
        Resource.String.battery_wizard_step3_body,
    ];

    private static readonly int[] OpenLabels =
    [
        Resource.String.battery_wizard_open_battery,
        Resource.String.battery_wizard_open_autostart,
        Resource.String.battery_wizard_open_secondary_launch,
    ];

    private int _step;
    private TextView? _stepIndicator;
    private TextView? _stepTitle;
    private TextView? _stepBody;
    private TextView? _status;
    private Button? _openButton;
    private Button? _nextButton;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_battery_setup);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.battery_wizard_title);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.battery_wizard_title);

        _stepIndicator = FindViewById<TextView>(Resource.Id.battery_wizard_step_indicator);
        _stepTitle = FindViewById<TextView>(Resource.Id.battery_wizard_step_title);
        _stepBody = FindViewById<TextView>(Resource.Id.battery_wizard_step_body);
        _status = FindViewById<TextView>(Resource.Id.battery_wizard_status);
        _openButton = FindViewById<Button>(Resource.Id.battery_wizard_open);
        _nextButton = FindViewById<Button>(Resource.Id.battery_wizard_next);
        var skipButton = FindViewById<Button>(Resource.Id.battery_wizard_skip);

        _step = savedInstanceState?.GetInt(StepStateKey, 0) ?? 0;
        if (_step < 0 || _step >= TotalSteps)
        {
            _step = 0;
        }

        if (_openButton is not null)
        {
            _openButton.Click += (_, _) => OpenCurrentStepSettings();
        }

        if (_nextButton is not null)
        {
            _nextButton.Click += (_, _) => MoveNext();
        }

        if (skipButton is not null)
        {
            skipButton.Text = GetString(Resource.String.battery_wizard_skip);
            skipButton.Click += (_, _) => Complete();
        }

        RenderStep();
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        if (EnsureThemeCurrent())
        {
            return;
        }

        base.OnResume();
        RenderStep();
    }

    /// <inheritdoc />
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt(StepStateKey, _step);
    }

    /// <inheritdoc />
    public override void OnBackPressed()
    {
        if (_step > 0)
        {
            _step--;
            RenderStep();
            return;
        }

        Complete();
    }

    /// <inheritdoc />
    public override bool OnOptionsItemSelected(IMenuItem item)
    {
        if (item.ItemId == Android.Resource.Id.Home)
        {
            Complete();
            return true;
        }

        return base.OnOptionsItemSelected(item);
    }

    private void MoveNext()
    {
        if (_step >= TotalSteps - 1)
        {
            Complete();
            return;
        }

        _step++;
        RenderStep();
    }

    private void Complete()
    {
        BatterySetupSettingsStore.MarkSeen(this);
        Finish();
    }

    private void OpenCurrentStepSettings()
    {
        var opened = _step switch
        {
            0 => AndroidBatterySettings.TryOpenBatteryOptimizationSettings(this),
            1 => AndroidBatterySettings.TryOpenAutostartSettings(this),
            2 => AndroidBatterySettings.TryOpenSecondaryLaunchSettings(this),
            _ => false
        };

        if (!opened)
        {
            SettingsUnavailableToast.Show(this);
        }
    }

    private void RenderStep()
    {
        if (_stepIndicator is not null)
        {
            _stepIndicator.Text = string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.battery_wizard_step_format),
                _step + 1,
                TotalSteps);
        }

        if (_stepTitle is not null)
        {
            _stepTitle.Text = GetString(StepTitles[_step]);
        }

        if (_stepBody is not null)
        {
            _stepBody.Text = GetString(StepBodies[_step]);
        }

        if (_openButton is not null)
        {
            _openButton.Text = GetString(OpenLabels[_step]);
        }

        if (_nextButton is not null)
        {
            _nextButton.Text = GetString(_step == TotalSteps - 1
                ? Resource.String.battery_wizard_done
                : Resource.String.battery_wizard_next);
        }

        if (_step == 0)
        {
            RenderBatteryStatus();
            return;
        }

        if (_status is not null)
        {
            _status.Text = GetString(Resource.String.settings_battery_status_check_settings);
        }
    }

    private void RenderBatteryStatus()
    {
        if (_status is null)
        {
            return;
        }

        _status.Text = GetString(BatteryStatusText.GetResId(this));
    }
}
