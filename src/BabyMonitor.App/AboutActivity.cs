using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Presentation;
using BabyMonitor.Application.Updates;

namespace BabyMonitor.App;

/// <summary>
/// Окно «О программе»: версия приложения, краткое описание, переход к экрану обновлений и
/// шаринг ссылки на последний релиз через системный ShareSheet с fallback на буфер обмена.
/// Activity только связывает View и действия; строки — в resources.
/// </summary>
[Activity(Label = "@string/about_label", Exported = false)]
public sealed class AboutActivity : PermissionActivity
{
    private const string LogTag = "BabyMonitor.About";

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        SetContentView(Resource.Layout.activity_about);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.about_label);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);

        var version = FindViewById<TextView>(Resource.Id.about_version);
        if (version is not null)
        {
            version.Text = string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.about_version_format),
                GetAppVersion());
        }

        var releaseLink = FindViewById<TextView>(Resource.Id.about_release_link);
        if (releaseLink is not null)
        {
            releaseLink.Text = string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.about_link_text),
                AppUpdateLinks.LatestReleasePageUrl);
            releaseLink.Clickable = true;
            releaseLink.Focusable = true;
            releaseLink.Click += (_, _) => OpenReleaseLink();
        }

        var updates = FindViewById<Button>(Resource.Id.about_updates_button);
        if (updates is not null)
        {
            updates.Click += (_, _) => OpenUpdates();
        }

        var share = FindViewById<Button>(Resource.Id.about_share_button);
        if (share is not null)
        {
            share.Click += (_, _) => ShareReleaseLink();
        }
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

    private void OpenUpdates()
    {
        StartActivity(new Intent(this, typeof(UpdateActivity)));
    }

    private void OpenReleaseLink()
    {
        var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(AppUpdateLinks.LatestReleasePageUrl));
        try
        {
            StartActivity(intent);
        }
        catch (Exception exception) when (exception is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            // Браузер/обработчик ссылки недоступен на прошивке: копируем ссылку, чтобы ей можно
            // было поделиться вручную, и не роняем экран.
            Log.Warn(LogTag, "Release link unavailable: " + exception.GetType().Name);
            CopyReleaseLinkToClipboard();
        }
    }

    private void ShareReleaseLink()
    {
        var url = AppUpdateLinks.LatestReleasePageUrl;
        var shareIntent = new Intent(Intent.ActionSend);
        shareIntent.SetType("text/plain");
        shareIntent.PutExtra(
            Intent.ExtraText,
            string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.about_share_text_format),
                url));
        shareIntent.PutExtra(
            Intent.ExtraSubject,
            GetString(Resource.String.about_share_subject));

        // На API 30+ предпроверка обработчика ACTION_SEND без <queries> даёт ложный null и
        // ломает ShareSheet; запускаем chooser сразу, а отсутствие обработчика ловим исключением.
        try
        {
            StartActivity(Intent.CreateChooser(shareIntent, GetString(Resource.String.about_share_chooser)));
        }
        catch (Exception exception) when (exception is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            // Обработчик пропал/недоступен (OEM-ограничения): копируем ссылку в буфер обмена,
            // чтобы пользователь всё равно мог поделиться вручную.
            Log.Warn(LogTag, "Share target unavailable: " + exception.GetType().Name);
            CopyReleaseLinkToClipboard();
        }
    }

    private void CopyReleaseLinkToClipboard()
    {
        try
        {
            var clipboard = (ClipboardManager?)GetSystemService(ClipboardService);
            if (clipboard is null)
            {
                Log.Warn(LogTag, "Clipboard service unavailable.");
                return;
            }

            clipboard.PrimaryClip = ClipData.NewPlainText(
                GetString(Resource.String.about_label),
                AppUpdateLinks.LatestReleasePageUrl);
            Toast.MakeText(this, Resource.String.about_link_copied, ToastLength.Short)?.Show();
        }
        catch (Exception exception) when (exception is Java.Lang.Exception or InvalidOperationException)
        {
            // Копирование — вспомогательное действие: ошибка логируется и не роняет Activity.
            Log.Warn(LogTag, "Clipboard copy failed: " + exception.GetType().Name);
        }
    }

    private string GetAppVersion()
    {
        try
        {
            var packageInfo = PackageManager?.GetPackageInfo(PackageName!, 0);
            return packageInfo?.VersionName ?? "?";
        }
        catch (PackageManager.NameNotFoundException exception)
        {
            Log.Warn(LogTag, "App version unavailable: " + exception.GetType().Name);
            return "?";
        }
    }
}
