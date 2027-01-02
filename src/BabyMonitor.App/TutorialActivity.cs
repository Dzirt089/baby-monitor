using System.Globalization;
using Android.App;
using Android.OS;
using Android.Views;
using Android.Widget;
using BabyMonitor.App.Composition;
using BabyMonitor.App.Presentation;

namespace BabyMonitor.App;

/// <summary>
/// Короткое пошаговое обучение: два телефона, выбор роли, сопряжение и мониторинг.
/// Открывается один раз при первом запуске и повторно по кнопкам «Обучение» и «?».
/// </summary>
[Activity(Label = "@string/tutorial_title", Exported = false)]
public sealed class TutorialActivity : ThemedActivity
{
    private static readonly int[] StepTitles =
    [
        Resource.String.tutorial_step1_title,
        Resource.String.tutorial_step2_title,
        Resource.String.tutorial_step3_title,
        Resource.String.tutorial_step4_title,
    ];

    private static readonly int[] StepBodies =
    [
        Resource.String.tutorial_step1_body,
        Resource.String.tutorial_step2_body,
        Resource.String.tutorial_step3_body,
        Resource.String.tutorial_step4_body,
    ];

    private const string StepStateKey = "tutorial_step";

    private int _step;
    private TextView? _stepBadge;
    private TextView? _stepIndicator;
    private TextView? _title;
    private TextView? _body;
    private Button? _back;
    private Button? _next;
    private Button? _skip;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_tutorial);
        EdgeToEdgeInsets.Apply(this);
        Title = GetString(Resource.String.tutorial_title);
        ActionBar?.SetDisplayHomeAsUpEnabled(true);
        ActionBar?.SetHomeActionContentDescription(Resource.String.cd_tutorial_back);

        _stepBadge = FindViewById<TextView>(Resource.Id.tutorial_step_badge);
        _stepIndicator = FindViewById<TextView>(Resource.Id.tutorial_step_indicator);
        _title = FindViewById<TextView>(Resource.Id.tutorial_title);
        _body = FindViewById<TextView>(Resource.Id.tutorial_body);
        _back = FindViewById<Button>(Resource.Id.tutorial_back);
        _next = FindViewById<Button>(Resource.Id.tutorial_next);
        _skip = FindViewById<Button>(Resource.Id.tutorial_skip);

        _step = savedInstanceState?.GetInt(StepStateKey, 0) ?? 0;
        if (_step < 0 || _step >= StepTitles.Length)
        {
            _step = 0;
        }

        if (_back is not null)
        {
            _back.Click += (_, _) => Move(-1);
        }

        if (_next is not null)
        {
            _next.Click += (_, _) => Move(1);
        }

        if (_skip is not null)
        {
            _skip.Click += (_, _) => Complete();
        }

        RenderStep();
    }

    /// <inheritdoc />
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt(StepStateKey, _step);
    }

    /// <inheritdoc />
    public override void OnBackPressed() => Complete();

    /// <inheritdoc />
    public override bool OnOptionsItemSelected(IMenuItem item)
    {
        if (item.ItemId == Android.Resource.Id.Home)
        {
            TutorialSettingsStore.MarkSeen(this);
            Finish();
            return true;
        }

        return base.OnOptionsItemSelected(item);
    }

    private void Move(int delta)
    {
        var next = _step + delta;
        if (next < 0 || next >= StepTitles.Length)
        {
            Complete();
            return;
        }

        _step = next;
        RenderStep();
    }

    private void Complete()
    {
        TutorialSettingsStore.MarkSeen(this);
        Finish();
    }

    private void RenderStep()
    {
        if (_stepBadge is not null)
        {
            _stepBadge.Text = (_step + 1).ToString(CultureInfo.InvariantCulture);
        }

        if (_stepIndicator is not null)
        {
            _stepIndicator.Text = string.Format(
                CultureInfo.InvariantCulture,
                GetString(Resource.String.tutorial_step_format),
                _step + 1,
                StepTitles.Length);
        }

        if (_title is not null)
        {
            _title.Text = GetString(StepTitles[_step]);
        }

        if (_body is not null)
        {
            _body.Text = GetString(StepBodies[_step]);
        }

        if (_back is not null)
        {
            _back.Visibility = _step == 0 ? ViewStates.Gone : ViewStates.Visible;
        }

        if (_next is not null)
        {
            _next.Text = GetString(_step == StepTitles.Length - 1
                ? Resource.String.tutorial_done
                : Resource.String.tutorial_next);
        }
    }
}
