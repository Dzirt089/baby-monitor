using Android.App;
using Android.Content;
using Android.Content.Res;
using BabyMonitor.App.Composition;

namespace BabyMonitor.App.Presentation;

/// <summary>
/// Базовая Activity с выбранным в настройках режимом темы. Для «Светлая»/«Тёмная» подменяет
/// <see cref="Configuration.UiMode"/> в базовом контексте, чтобы использовались существующие
/// ресурсы <c>values</c>/<c>values-night</c> и тема <c>Theme.BabyMonitor</c>; для «Системная»
/// конфигурация не трогается. При смене режима экран пересоздаётся в <see cref="OnResume"/>.
/// </summary>
public abstract class ThemedActivity : Activity
{
    private ThemeMode _appliedThemeMode = ThemeMode.System;
    private bool _themeRecreateRequested;

    /// <inheritdoc />
    protected override void AttachBaseContext(Context? newBase)
    {
        if (newBase is null)
        {
            base.AttachBaseContext(newBase);
            return;
        }

        _themeRecreateRequested = false;
        _appliedThemeMode = ThemeSettingsStore.GetMode(newBase);
        if (_appliedThemeMode == ThemeMode.System)
        {
            base.AttachBaseContext(newBase);
            return;
        }

        var configuration = newBase.Resources?.Configuration;
        if (configuration is null)
        {
            base.AttachBaseContext(newBase);
            return;
        }

        var themed = new Configuration(configuration);
        var nightBits = _appliedThemeMode == ThemeMode.Dark ? UiMode.NightYes : UiMode.NightNo;
        // Перечисление UiMode — актуальный аналог устаревших констант Configuration.UiModeNight*.
        themed.UiMode = (themed.UiMode & ~UiMode.NightMask) | nightBits;
        base.AttachBaseContext(newBase.CreateConfigurationContext(themed));
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        if (EnsureThemeCurrent())
        {
            return;
        }

        base.OnResume();
    }

    /// <summary>
    /// Проверяет, изменился ли выбранный режим темы после <see cref="AttachBaseContext"/>.
    /// При изменении однократно пересоздаёт Activity и возвращает true, чтобы вызывающий
    /// <c>OnResume</c> не выполнял побочные действия у обречённого экземпляра.
    /// </summary>
    /// <returns>True, если Activity пересоздаётся или пересоздание уже запрошено.</returns>
    protected bool EnsureThemeCurrent()
    {
        if (_themeRecreateRequested)
        {
            return true;
        }

        if (IsFinishing)
        {
            return false;
        }

        if (ThemeSettingsStore.GetMode(this) == _appliedThemeMode)
        {
            return false;
        }

        _themeRecreateRequested = true;
        Recreate();
        return true;
    }
}
