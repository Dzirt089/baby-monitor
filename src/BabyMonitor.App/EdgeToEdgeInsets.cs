using Android.App;
using Android.OS;
using Android.Views;

namespace BabyMonitor.App;

/// <summary>
/// Edge-to-edge для targetSdk 36 (Android 15+): применяет отступы systemBars, displayCutout и IME
/// к корневому view экрана с сохранением его базового padding. На API &lt; 30 используется fallback
/// через <c>SystemWindowInset*</c>, на 30+ — через <c>WindowInsets.Type</c>.
/// </summary>
internal static class EdgeToEdgeInsets
{
    /// <summary>
    /// Вешает платформенный listener на корневой view, уже установленный через SetContentView.
    /// </summary>
    public static void Apply(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        var window = activity.Window;
        if (window is null)
        {
            return;
        }

        // На API < 30 системный decor сам укладывает контент вне системных баров; на API 30+
        // включаем edge-to-edge явно (targetSdk 36 требует его на Android 15+ принудительно).
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
#pragma warning disable CA1422 // API 35+ включает edge-to-edge принудительно; вызов нужен для API 30–34.
            window.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
        }

        // Единственный источник нижнего отступа над клавиатурой — наш listener (WindowInsets.Type.Ime).
        // Если оставить AdjustResize (его использует PairingActivity), на API 30+ окно само
        // сдвигается под клавиатуру и мы добавляем тот же отступ повторно — двойной зазор.
        // На API < 30 edge-to-edge ниже не включается, и там правит системный AdjustResize из атрибута.
        window.SetSoftInputMode(SoftInput.AdjustNothing);

        // Insets применяются к DecorView, а не к android.R.id.Content: DecorView содержит и
        // ActionBar, и контент, поэтому только так заголовок ActionBar получает отступ от
        // status bar/выреза. Padding на Content не дублируется.
        var decor = window.DecorView;
        if (decor is null)
        {
            return;
        }

        var baseLeft = decor.PaddingLeft;
        var baseTop = decor.PaddingTop;
        var baseRight = decor.PaddingRight;
        var baseBottom = decor.PaddingBottom;
        decor.SetOnApplyWindowInsetsListener(new WindowInsetsListener(baseLeft, baseTop, baseRight, baseBottom));
        decor.RequestApplyInsets();
    }

    /// <summary>
    /// Читает отступы из WindowInsets с учётом версии API. Выделено отдельно для проверки в тестах
    /// (чистая арифметика без платформенных типов не требуется: тест проверяет контракт вызова).
    /// </summary>
    private sealed class WindowInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly int _baseLeft;
        private readonly int _baseTop;
        private readonly int _baseRight;
        private readonly int _baseBottom;

        public WindowInsetsListener(int baseLeft, int baseTop, int baseRight, int baseBottom)
        {
            _baseLeft = baseLeft;
            _baseTop = baseTop;
            _baseRight = baseRight;
            _baseBottom = baseBottom;
        }

        public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
        {
            if (view is null || insets is null)
            {
                return insets!;
            }

            int left;
            int top;
            int right;
            int bottom;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(
                    WindowInsets.Type.SystemBars()
                    | WindowInsets.Type.DisplayCutout()
                    | WindowInsets.Type.Ime());
                left = bars.Left;
                top = bars.Top;
                right = bars.Right;
                bottom = bars.Bottom;
            }
            else
            {
                left = insets.SystemWindowInsetLeft;
                top = insets.SystemWindowInsetTop;
                right = insets.SystemWindowInsetRight;
                bottom = insets.SystemWindowInsetBottom;
            }

            view.SetPadding(
                _baseLeft + left,
                _baseTop + top,
                _baseRight + right,
                _baseBottom + bottom);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                // Иначе те же insets доходят до платформенного ActionBarOverlayLayout и он
                // повторно сдвигает ActionBar вниз, перекрывая верх контента.
                return WindowInsets.Consumed;
            }

            return insets;
        }
    }
}
