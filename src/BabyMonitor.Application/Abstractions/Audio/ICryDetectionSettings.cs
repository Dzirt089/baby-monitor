namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Источник настройки «Распознавать плач (ИИ)» (D14). Реализуется тем же хранилищем настроек
/// Parent, что и <see cref="IAudioDetectionSettings"/> (Task 19), ключ <c>cry_ai_enabled</c>,
/// по умолчанию <c>true</c>. Когда выключено, классификатор не вызывается и attention остаётся
/// на DSP-детекторе.
/// </summary>
public interface ICryDetectionSettings
{
    /// <summary>true — нейроклассификатор плача включён пользователем.</summary>
    bool CryAiEnabled { get; }
}
