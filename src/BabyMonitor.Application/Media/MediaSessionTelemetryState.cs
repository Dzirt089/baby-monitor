namespace BabyMonitor.Application.Media;

/// <summary>
/// РџРѕС‚РѕРєРѕР±РµР·РѕРїР°СЃРЅРѕРµ РёР·РјРµРЅСЏРµРјРѕРµ СЃРѕСЃС‚РѕСЏРЅРёРµ С‚РµР»РµРјРµС‚СЂРёРё media-СЃРµР°РЅСЃР° (F13): СЃС‡С‘С‚С‡РёРєРё РєР°РґСЂРѕРІ,
/// РїРµСЂРµРїРѕРґРєР»СЋС‡РµРЅРёР№, РїСЂРѕРїСѓС‰РµРЅРЅС‹С… Рё РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРЅС‹С… FEC РєР°РґСЂРѕРІ Рё РІСЂРµРјСЏ РїРѕСЃР»РµРґРЅРµРіРѕ РєР°РґСЂР°.
/// Р’С‹РЅРµСЃРµРЅРѕ РёР· <see cref="MonitoringMediaCoordinator"/>; <see cref="Build"/> СЃРѕР±РёСЂР°РµС‚ immutable
/// <see cref="MediaSessionTelemetry"/>. РќРµ СЃРѕРґРµСЂР¶РёС‚ Р°СѓРґРёРѕРґР°РЅРЅС‹С…, СЃРµРєСЂРµС‚РѕРІ Рё PII.
/// </summary>
/// <remarks>
/// <para>
/// Р’СЃРµ РёР·РјРµРЅРµРЅРёСЏ СЃС‡С‘С‚С‡РёРєРѕРІ РІС‹РїРѕР»РЅСЏСЋС‚СЃСЏ С‡РµСЂРµР· <see cref="Interlocked"/>: <c>Record*</c> РјРѕРіСѓС‚
/// РІС‹Р·С‹РІР°С‚СЊСЃСЏ РёР· media-С†РёРєР»Р° Рё watchdog-РїРѕС‚РѕРєР° РѕРґРЅРѕРІСЂРµРјРµРЅРЅРѕ СЃ РїСѓР±Р»РёРєР°С†РёРµР№ СЃРЅРёРјРєР°.
/// </para>
/// <para>
/// <see cref="Reset"/> РѕР±РЅСѓР»СЏРµС‚ СЃС‡С‘С‚С‡РёРєРё Рё С„РёРєСЃРёСЂСѓРµС‚ РјРѕРјРµРЅС‚ СЃС‚Р°СЂС‚Р° СЃРµР°РЅСЃР°. Р”Рѕ РїРµСЂРІРѕРіРѕ
/// <see cref="Reset"/> РІСЂРµРјСЏ СЃС‚Р°СЂС‚Р° СЃС‡РёС‚Р°РµС‚СЃСЏ СЂР°РІРЅС‹Рј С‚РµРєСѓС‰РµРјСѓ РІСЂРµРјРµРЅРё <see cref="TimeProvider"/>,
/// РїРѕСЌС‚РѕРјСѓ uptime РЅРµ РѕС‚СЂРёС†Р°С‚РµР»РµРЅ Рё РїРѕСЃР»Рµ <c>Record*</c> РґРѕ СЃС‚Р°СЂС‚Р°.
/// </para>
/// </remarks>
public sealed class MediaSessionTelemetryState
{
    private readonly TimeProvider _timeProvider;

    private long _sentFrames;
    private long _receivedFrames;
    private int _reconnectAttempts;
    private long _droppedFrames;
    private long _recoveredFrames;
    private long _lastMediaFrameAtUnixMilliseconds = -1;
    private long _startedAtUnixMilliseconds;

    /// <summary>РЎРѕР·РґР°С‘С‚ СЃРѕСЃС‚РѕСЏРЅРёРµ С‚РµР»РµРјРµС‚СЂРёРё media-СЃРµР°РЅСЃР°.</summary>
    /// <param name="timeProvider">РРЅР¶РµРєС‚РёСЂРѕРІР°РЅРЅРѕРµ РІСЂРµРјСЏ (fake РІ С‚РµСЃС‚Р°С…).</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> СЂР°РІРµРЅ null.</exception>
    public MediaSessionTelemetryState(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _startedAtUnixMilliseconds = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
    }

    /// <summary>Р’СЂРµРјСЏ РїРѕСЃР»РµРґРЅРµРіРѕ СѓСЃРїРµС€РЅРѕРіРѕ media-РєР°РґСЂР°; null, РµСЃР»Рё РєР°РґСЂРѕРІ РµС‰С‘ РЅРµ Р±С‹Р»Рѕ.</summary>
    public DateTimeOffset? LastMediaFrameAt
    {
        get
        {
            var milliseconds = Interlocked.Read(ref _lastMediaFrameAtUnixMilliseconds);
            return milliseconds >= 0 ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
        }
    }

    /// <summary>
    /// РћР±РЅСѓР»СЏРµС‚ РІСЃРµ СЃС‡С‘С‚С‡РёРєРё, РјРѕРјРµРЅС‚ РїРѕСЃР»РµРґРЅРµРіРѕ РєР°РґСЂР° Рё С„РёРєСЃРёСЂСѓРµС‚ РјРѕРјРµРЅС‚ СЃС‚Р°СЂС‚Р° СЃРµР°РЅСЃР°.
    /// </summary>
    /// <param name="now">РњРѕРјРµРЅС‚ СЃС‚Р°СЂС‚Р° media-СЃРµР°РЅСЃР°.</param>
    public void Reset(DateTimeOffset now)
    {
        Interlocked.Exchange(ref _sentFrames, 0);
        Interlocked.Exchange(ref _receivedFrames, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
        Interlocked.Exchange(ref _recoveredFrames, 0);
        Interlocked.Exchange(ref _reconnectAttempts, 0);
        Interlocked.Exchange(ref _lastMediaFrameAtUnixMilliseconds, -1);
        Interlocked.Exchange(ref _startedAtUnixMilliseconds, now.ToUnixTimeMilliseconds());
    }

    /// <summary>РЈС‡РёС‚С‹РІР°РµС‚ СѓСЃРїРµС€РЅРѕ РѕС‚РїСЂР°РІР»РµРЅРЅС‹Р№ Р°СѓРґРёРѕРєР°РґСЂ (Child).</summary>
    public void RecordSent()
    {
        Interlocked.Increment(ref _sentFrames);
        RecordMediaFrameTimestamp();
    }

    /// <summary>РЈС‡РёС‚С‹РІР°РµС‚ РїСЂРёРЅСЏС‚С‹Р№ Р°СѓРґРёРѕРєР°РґСЂ (Parent).</summary>
    public void RecordReceived()
    {
        Interlocked.Increment(ref _receivedFrames);
        RecordMediaFrameTimestamp();
    }

    /// <summary>РЈС‡РёС‚С‹РІР°РµС‚ РїРѕРїС‹С‚РєСѓ Р°РІС‚РѕРјР°С‚РёС‡РµСЃРєРѕРіРѕ РїРµСЂРµРїРѕРґРєР»СЋС‡РµРЅРёСЏ.</summary>
    public void RecordReconnectAttempt() => Interlocked.Increment(ref _reconnectAttempts);

    /// <summary>РЈС‡РёС‚С‹РІР°РµС‚ РїСЂРѕРїСѓС‰РµРЅРЅС‹Р№ Р±РёС‚С‹Р№ РёР»Рё РЅРµ РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРЅС‹Р№ FEC Р°СѓРґРёРѕРєР°РґСЂ (Parent).</summary>
    public void RecordDropped() => Interlocked.Increment(ref _droppedFrames);

    /// <summary>РЈС‡РёС‚С‹РІР°РµС‚ РєР°РґСЂ, РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРЅС‹Р№ РёР· in-band FEC РїСЂРµРґС‹РґСѓС‰РµРіРѕ РєР°РґСЂР° (Parent).</summary>
    public void RecordRecovered() => Interlocked.Increment(ref _recoveredFrames);

    /// <summary>
    /// РЎРѕР±РёСЂР°РµС‚ immutable СЃРЅРёРјРѕРє С‚РµР»РµРјРµС‚СЂРёРё: СЃС‡С‘С‚С‡РёРєРё, uptime РѕС‚ РїРѕСЃР»РµРґРЅРµРіРѕ <see cref="Reset"/>
    /// Рё РІСЂРµРјСЏ РїРѕСЃР»РµРґРЅРµРіРѕ media-РєР°РґСЂР°. Uptime РЅРёРєРѕРіРґР° РЅРµ РѕС‚СЂРёС†Р°С‚РµР»РµРЅ.
    /// </summary>
    /// <param name="timeProvider">РРЅР¶РµРєС‚РёСЂРѕРІР°РЅРЅРѕРµ РІСЂРµРјСЏ РґР»СЏ СЂР°СЃС‡С‘С‚Р° uptime.</param>
    /// <param name="lastMediaFrameAt">Р’СЂРµРјСЏ РїРѕСЃР»РµРґРЅРµРіРѕ СѓСЃРїРµС€РЅРѕРіРѕ media-РєР°РґСЂР° Р»РёР±Рѕ null.</param>
    /// <returns>РЎРЅРёРјРѕРє С‚РµР»РµРјРµС‚СЂРёРё; РІСЃРµ СЃС‡С‘С‚С‡РёРєРё РЅРµРѕС‚СЂРёС†Р°С‚РµР»СЊРЅС‹.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> СЂР°РІРµРЅ null.</exception>
    public MediaSessionTelemetry Build(TimeProvider timeProvider, DateTimeOffset? lastMediaFrameAt)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        var startedAt = DateTimeOffset.FromUnixTimeMilliseconds(
            Interlocked.Read(ref _startedAtUnixMilliseconds));
        var uptime = timeProvider.GetUtcNow() - startedAt;
        return new MediaSessionTelemetry(
            Interlocked.Read(ref _sentFrames),
            Interlocked.Read(ref _receivedFrames),
            Volatile.Read(ref _reconnectAttempts),
            uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime,
            lastMediaFrameAt,
            Interlocked.Read(ref _droppedFrames),
            Interlocked.Read(ref _recoveredFrames));
    }

    private void RecordMediaFrameTimestamp() =>
        Interlocked.Exchange(
            ref _lastMediaFrameAtUnixMilliseconds,
            _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
}
