using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;
using BabyMonitor.Platform.Android.Power;

namespace BabyMonitor.App;

/// <summary>
/// Экран «Настройки»: настройка батареи (фоновая работа, автозагрузка, косвенный запуск OEM,
/// повторный запуск мастера) и выбор темы. Доступен всем ролям; строки — в resources.
/// </summary>
[Activity(Label = "@string/settings_title", Exported = false)]
public sealed class SettingsActivity : PermissionActivity
{
    private TextView? _backgroundStatus;
    private TextView? _autostartStatus;
    private TextView? _secondaryLaunchStatus;
    private RadioGroup? _themeGroup;
    private bool _updatingThemeSelection;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        SetContentView(Resource.Layout.activity_settings);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.settings_title);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.settings_title);

        _backgroundStatus = FindViewById<TextView>(Resource.Id.settings_background_status);
        _autostartStatus = FindViewById<TextView>(Resource.Id.settings_autostart_status);
        _secondaryLaunchStatus = FindViewById<TextView>(Resource.Id.settings_secondary_launch_status);

        var backgroundOpen = FindViewById<Button>(Resource.Id.settings_background_open);
        if (backgroundOpen is not null)
        {
            backgroundOpen.Click += (_, _) => OpenBatteryOptimizationSettings();
        }

        var autostartOpen = FindViewById<Button>(Resource.Id.settings_autostart_open);
        if (autostartOpen is not null)
        {
            autostartOpen.Click += (_, _) => OpenAutostartSettings();
        }

        var secondaryLaunchOpen = FindViewById<Button>(Resource.Id.settings_secondary_launch_open);
        if (secondaryLaunchOpen is not null)
        {
            secondaryLaunchOpen.Click += (_, _) => OpenSecondaryLaunchSettings();
        }

        var wizardOpen = FindViewById<Button>(Resource.Id.settings_battery_wizard_open);
        if (wizardOpen is not null)
        {
            wizardOpen.Click += (_, _) => OpenBatterySetupWizard();
        }

        _themeGroup = FindViewById<RadioGroup>(Resource.Id.theme_group);
        if (_themeGroup is not null)
        {
            var checkedId = MapThemeModeToRadioId(ThemeSettingsStore.GetMode(this));
            _updatingThemeSelection = true;
            try
            {
                _themeGroup.Check(checkedId);
            }
            finally
            {
                _updatingThemeSelection = false;
            }

            _themeGroup.CheckedChange += OnThemeCheckedChanged;
        }

        RenderBatteryStatus();
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        if (EnsureThemeCurrent())
        {
            return;
        }

        base.OnResume();
        RenderBatteryStatus();
    }

    /// <inheritdoc />
    public override bool OnOptionsItemSelected(IMenuItem item)
    {
        if (item.ItemId == Android.Resource.Id.Home)
        {
            Finish();
            return true;
        }

        return base.OnOptionsItemSelected(item);
    }

    /// <summary>
    /// Обновляет статусы раздела батареи через <see cref="BatteryStatusText"/>;
    /// статусы автозагрузки и косвенного запуска публичного API не имеют.
    /// </summary>
    private void RenderBatteryStatus()
    {
        if (_backgroundStatus is not null)
        {
            _backgroundStatus.Text = GetString(BatteryStatusText.GetResId(this));
        }

        var checkSettingsText = GetString(Resource.String.settings_battery_status_check_settings);
        if (_autostartStatus is not null)
        {
            _autostartStatus.Text = checkSettingsText;
        }

        if (_secondaryLaunchStatus is not null)
        {
            _secondaryLaunchStatus.Text = checkSettingsText;
        }
    }

    private void OpenBatteryOptimizationSettings()
    {
        if (!AndroidBatterySettings.TryOpenBatteryOptimizationSettings(this))
        {
            SettingsUnavailableToast.Show(this);
        }
    }

    private void OpenAutostartSettings()
    {
        if (!AndroidBatterySettings.TryOpenAutostartSettings(this))
        {
            SettingsUnavailableToast.Show(this);
        }
    }

    private void OpenSecondaryLaunchSettings()
    {
        if (!AndroidBatterySettings.TryOpenSecondaryLaunchSettings(this))
        {
            SettingsUnavailableToast.Show(this);
        }
    }

    private void OpenBatterySetupWizard()
    {
        StartActivity(new Intent(this, typeof(BatterySetupActivity)));
    }

    private void OnThemeCheckedChanged(object? sender, RadioGroup.CheckedChangeEventArgs args)
    {
        if (_updatingThemeSelection)
        {
            return;
        }

        var checkedId = args.CheckedId;
        if (checkedId == -1)
        {
            return;
        }

        var mode = MapRadioIdToThemeMode(checkedId);
        if (mode == ThemeSettingsStore.GetMode(this))
        {
            return;
        }

        ThemeSettingsStore.SetMode(this, mode);
        Recreate();
    }

    private static int MapThemeModeToRadioId(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => Resource.Id.theme_light,
        ThemeMode.Dark => Resource.Id.theme_dark,
        _ => Resource.Id.theme_system
    };

    private static ThemeMode MapRadioIdToThemeMode(int checkedId) => checkedId switch
    {
        var id when id == Resource.Id.theme_light => ThemeMode.Light,
        var id when id == Resource.Id.theme_dark => ThemeMode.Dark,
        _ => ThemeMode.System
    };
}
