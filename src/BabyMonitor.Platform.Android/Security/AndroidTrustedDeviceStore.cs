using System.Text.Json;
using Android.Content;
using Android.Util;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.Resources;
using AppResult = BabyMonitor.Application.Results.Result;

namespace BabyMonitor.Platform.Android.Security;

/// <summary>
/// Trusted store на SharedPreferences: только публичные данные (SPKI, fingerprint, роль, время).
/// Секреты/private keys не сохраняются. Повреждённые записи отбрасываются, JSON-ошибка → store_failed.
/// </summary>
public sealed class AndroidTrustedDeviceStore : ITrustedDeviceStore
{
    private const string PreferencesName = "babymonitor_security";
    private const string DevicesKey = "trusted_devices_v1";
    private const string LogTag = "BabyMonitor.Security";

    // Все экземпляры работают с одним SharedPreferences (PreferencesName), поэтому
    // чтение-изменение-запись сериализуется общим static lock, а не instance-полем.
    private static readonly object PreferencesLock = new();
    private readonly Context _context;
    private readonly ISharedPreferences _preferences;

    /// <summary>Создаёт store поверх private SharedPreferences приложения.</summary>
    /// <param name="context">Android context приложения.</param>
    public AndroidTrustedDeviceStore(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var applicationContext = context.ApplicationContext ?? context;
        _context = applicationContext;
        _preferences = applicationContext.GetSharedPreferences(PreferencesName, FileCreationMode.Private)
            ?? throw new ArgumentException("SharedPreferences недоступны.", nameof(context));
    }

    /// <inheritdoc />
    public Task<Result<PairedDevice?>> FindAsync(string fingerprintSha256, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprintSha256);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(
            () =>
            {
                lock (PreferencesLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var loaded = Load();
                    if (!loaded.IsSuccess)
                    {
                        return Result<PairedDevice?>.Failure(loaded.Error!);
                    }

                    var match = loaded.Value.FirstOrDefault(device =>
                        string.Equals(device.PeerIdentity.FingerprintSha256, fingerprintSha256, StringComparison.Ordinal));
                    return Result<PairedDevice?>.Success(match);
                }
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<PairedDevice>>> GetAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(
            () =>
            {
                lock (PreferencesLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var loaded = Load();
                    return loaded.IsSuccess
                        ? Result<IReadOnlyList<PairedDevice>>.Success(loaded.Value)
                        : Result<IReadOnlyList<PairedDevice>>.Failure(loaded.Error!);
                }
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<AppResult> SaveAsync(PairedDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(
            () =>
            {
                lock (PreferencesLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var loaded = Load();
                    if (!loaded.IsSuccess)
                    {
                        return AppResult.Failure(loaded.Error!);
                    }

                    var devices = loaded.Value
                        .Where(existing => !string.Equals(
                            existing.PeerIdentity.FingerprintSha256,
                            device.PeerIdentity.FingerprintSha256,
                            StringComparison.Ordinal))
                        .ToList();
                    devices.Add(device);
                    return Persist(devices);
                }
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<AppResult> RemoveAsync(string fingerprintSha256, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprintSha256);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(
            () =>
            {
                lock (PreferencesLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var loaded = Load();
                    if (!loaded.IsSuccess)
                    {
                        return AppResult.Failure(loaded.Error!);
                    }

                    var devices = loaded.Value
                        .Where(device => !string.Equals(
                            device.PeerIdentity.FingerprintSha256,
                            fingerprintSha256,
                            StringComparison.Ordinal))
                        .ToList();
                    return Persist(devices);
                }
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<bool>> IsTrustedAsync(string fingerprintSha256, CancellationToken cancellationToken)
    {
        var found = await FindAsync(fingerprintSha256, cancellationToken).ConfigureAwait(false);
        return found.IsSuccess
            ? Result<bool>.Success(found.Value is not null)
            : Result<bool>.Failure(found.Error!);
    }

    private Result<List<PairedDevice>> Load()
    {
        string? json;
        try
        {
            json = _preferences.GetString(DevicesKey, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn(LogTag, "Trusted store read failed: " + exception.GetType().Name);
            return Result<List<PairedDevice>>.Failure(StoreFailure());
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<List<PairedDevice>>.Success([]);
        }

        try
        {
            var dtos = JsonSerializer.Deserialize<List<TrustedDeviceDto>>(json) ?? [];
            var devices = new List<PairedDevice>(dtos.Count);
            foreach (var dto in dtos)
            {
                if (TryCreateDevice(dto, out var device))
                {
                    devices.Add(device);
                }
            }

            return Result<List<PairedDevice>>.Success(devices);
        }
        catch (JsonException exception)
        {
            Log.Warn(LogTag, "Trusted store JSON is corrupted: " + exception.GetType().Name);
            return Result<List<PairedDevice>>.Failure(StoreFailure());
        }
    }

    private AppResult Persist(IReadOnlyList<PairedDevice> devices)
    {
        try
        {
            var dtos = devices.Select(ToDto).ToArray();
            var json = JsonSerializer.Serialize(dtos);
            using var editor = _preferences.Edit();
            if (editor is null)
            {
                return AppResult.Failure(StoreFailure());
            }

            editor.PutString(DevicesKey, json);
            return editor.Commit()
                ? AppResult.Success()
                : AppResult.Failure(StoreFailure());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn(LogTag, "Trusted store write failed: " + exception.GetType().Name);
            return AppResult.Failure(StoreFailure());
        }
    }

    private static TrustedDeviceDto ToDto(PairedDevice device) => new()
    {
        FingerprintSha256 = device.PeerIdentity.FingerprintSha256,
        SubjectPublicKeyInfo = Convert.ToBase64String(device.PeerIdentity.SubjectPublicKeyInfo.ToArray()),
        LocalRole = device.LocalRole.ToString(),
        PairedAtUnixSeconds = device.PairedAt.ToUnixTimeSeconds()
    };

    private static bool TryCreateDevice(TrustedDeviceDto? dto, out PairedDevice device)
    {
        device = null!;
        if (dto is null
            || string.IsNullOrWhiteSpace(dto.FingerprintSha256)
            || string.IsNullOrWhiteSpace(dto.SubjectPublicKeyInfo)
            || string.IsNullOrWhiteSpace(dto.LocalRole)
            || (!string.Equals(dto.LocalRole, nameof(DeviceRole.Child), StringComparison.Ordinal)
                && !string.Equals(dto.LocalRole, nameof(DeviceRole.Parent), StringComparison.Ordinal)))
        {
            return false;
        }

        var role = string.Equals(dto.LocalRole, nameof(DeviceRole.Child), StringComparison.Ordinal)
            ? DeviceRole.Child
            : DeviceRole.Parent;

        try
        {
            var spki = Convert.FromBase64String(dto.SubjectPublicKeyInfo);
            var identity = DeviceIdentityPublicKey.FromSubjectPublicKeyInfo(spki);
            if (!string.Equals(identity.FingerprintSha256, dto.FingerprintSha256, StringComparison.Ordinal))
            {
                return false;
            }

            device = new PairedDevice(identity, role, DateTimeOffset.FromUnixTimeSeconds(dto.PairedAtUnixSeconds));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return false;
        }
    }

    private Error StoreFailure() =>
        new(
            PairingErrorCodes.StoreFailed,
            AndroidStringResources.GetRequired(_context, PlatformStringKeys.SecurityTrustedStoreFailed));

    private sealed class TrustedDeviceDto
    {
        public string FingerprintSha256 { get; set; } = string.Empty;

        public string SubjectPublicKeyInfo { get; set; } = string.Empty;

        public string LocalRole { get; set; } = string.Empty;

        public long PairedAtUnixSeconds { get; set; }
    }
}
