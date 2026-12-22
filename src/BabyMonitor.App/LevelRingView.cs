using Android.Content;
using Android.Graphics;
using Android.Util;
using Android.Views;

namespace BabyMonitor.App;

/// <summary>
/// Круговой индикатор уровня звука для роли Child: кольцо прогресса и процент в центре.
/// </summary>
public sealed class LevelRingView : View
{
    private readonly Paint _trackPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _ringPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _textPaint = new(PaintFlags.AntiAlias);
    private readonly RectF _bounds = new();
    private readonly float _strokeWidth;
    private int _level;

    /// <summary>Создаёт представление из XML.</summary>
    public LevelRingView(Context context)
        : base(context)
    {
        _strokeWidth = Initialize(context);
    }

    /// <summary>Создаёт представление с атрибутами XML.</summary>
    public LevelRingView(Context context, IAttributeSet? attrs)
        : base(context, attrs)
    {
        _strokeWidth = Initialize(context);
    }

    /// <summary>Создаёт представление с атрибутами XML и стилем.</summary>
    public LevelRingView(Context context, IAttributeSet? attrs, int defStyleAttr)
        : base(context, attrs, defStyleAttr)
    {
        _strokeWidth = Initialize(context);
    }

    /// <summary>Устанавливает уровень звука в процентах (0–100).</summary>
    public void SetLevel(int level)
    {
        var clamped = Math.Clamp(level, 0, 100);
        if (clamped == _level)
        {
            return;
        }

        _level = clamped;
        Invalidate();
    }

    /// <inheritdoc />
    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var centerX = Width / 2f;
        var centerY = Height / 2f;
        var radius = Math.Min(centerX, centerY) - (_strokeWidth / 2f);
        if (radius <= 0f)
        {
            return;
        }

        _bounds.Set(centerX - radius, centerY - radius, centerX + radius, centerY + radius);
        canvas.DrawArc(_bounds, -90f, 360f, false, _trackPaint);
        if (_level > 0)
        {
            canvas.DrawArc(_bounds, -90f, 360f * _level / 100f, false, _ringPaint);
        }

        var text = _level.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
        var baseline = centerY - ((_textPaint.Descent() + _textPaint.Ascent()) / 2f);
        canvas.DrawText(text, centerX, baseline, _textPaint);
    }

    private float Initialize(Context context)
    {
        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        var strokeWidth = 12f * density;
        _trackPaint.SetStyle(Paint.Style.Stroke);
        _trackPaint.StrokeWidth = strokeWidth;
        _trackPaint.StrokeCap = Paint.Cap.Round;
        _trackPaint.Color = new Color(context.GetColor(Resource.Color.surface_variant));
        _ringPaint.SetStyle(Paint.Style.Stroke);
        _ringPaint.StrokeWidth = strokeWidth;
        _ringPaint.StrokeCap = Paint.Cap.Round;
        _ringPaint.Color = new Color(context.GetColor(Resource.Color.primary));
        _textPaint.TextAlign = Paint.Align.Center;
        _textPaint.TextSize = 28f * density;
        _textPaint.SetTypeface(Typeface.DefaultBold);
        _textPaint.Color = new Color(context.GetColor(Resource.Color.on_surface));
        return strokeWidth;
    }
}
