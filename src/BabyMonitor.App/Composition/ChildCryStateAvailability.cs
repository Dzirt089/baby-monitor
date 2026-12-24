using BabyMonitor.Application.Media;

namespace BabyMonitor.App.Composition;

/// <summary>
/// App-слой проверки наличия CryState в снимке media-сессии: UI показывает «н/д» вместо
/// ложного «активен нет», пока Parent не получил хотя бы одно сообщение CryState от Child.
/// </summary>
internal static class ChildCryStateAvailability
{
    /// <summary>True, если в снимке подтверждено получение CryState от Child.</summary>
    /// <param name="media">Снимок media-сессии Parent.</param>
    public static bool IsKnown(MediaSessionSnapshot? media) =>
        media?.ChildCryStateReceived == true;
}
