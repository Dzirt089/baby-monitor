using Android.Runtime;
using Android.Security.Keystore;
using Android.Util;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using Java.Security;
using Java.Security.Spec;

namespace BabyMonitor.Platform.Android.Security;

/// <summary>
/// Android Keystore adapter долгосрочной identity: ECDSA P-256, private key non-exportable.
/// Наружу отдаются только SubjectPublicKeyInfo и подпись; секреты не логируются.
/// </summary>
public sealed class AndroidKeystorePairingKeyStore : IPairingKeyStore
{
    private const string AndroidKeyStoreProvider = "AndroidKeyStore";
    private const string KeyAlias = "babymonitor_identity_v1";
    private const string SignatureAlgorithm = "SHA256withECDSA";
    private const string CurveName = "secp256r1";
    private const string LogTag = "BabyMonitor.Security";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string, string> _resolveString;

    /// <summary>Создаёт адаптер Keystore с резолвером пользовательских строк.</summary>
    /// <param name="resolveString">Резолвер ресурса по имени из <see cref="PlatformStringKeys"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="resolveString"/> равен <see langword="null"/>.</exception>
    public AndroidKeystorePairingKeyStore(Func<string, string> resolveString)
    {
        ArgumentNullException.ThrowIfNull(resolveString);
        _resolveString = resolveString;
    }

    /// <inheritdoc />
    public async Task<Result<DeviceIdentityPublicKey>> GetOrCreateIdentityAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var keyStore = LoadKeyStore();
            if (keyStore is null)
            {
                return KeystoreFailure();
            }

            if (!keyStore.ContainsAlias(KeyAlias))
            {
                GenerateIdentity();
                keyStore.Dispose();
                keyStore = LoadKeyStore();
                if (keyStore is null)
                {
                    return KeystoreFailure();
                }
            }

            using (keyStore)
            {
                return ReadIdentity(keyStore);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn(LogTag, "Keystore identity operation failed: " + exception.GetType().Name);
            return KeystoreFailure();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SignAsync(byte[] data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        cancellationToken.ThrowIfCancellationRequested();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var keyStore = LoadKeyStore();
            if (keyStore is null)
            {
                return Result<byte[]>.Failure(KeystoreError());
            }

            using (keyStore)
            {
                var keyEntry = keyStore.GetKey(KeyAlias, null);
                var privateKey = TryCastPrivateKey(keyEntry);
                if (privateKey is null)
                {
                    Log.Warn(LogTag, "Keystore key lookup failed: private key is unavailable.");
                    return Result<byte[]>.Failure(new Error(
                        PairingErrorCodes.KeystoreUnavailable,
                        _resolveString(PlatformStringKeys.SecurityKeystoreKeyMissing)));
                }

                var signature = Signature.GetInstance(SignatureAlgorithm);
                if (signature is null)
                {
                    return Result<byte[]>.Failure(KeystoreError());
                }

                using (signature)
                {
                    signature.InitSign(privateKey);
                    signature.Update(data);
                    var signed = signature.Sign();
                    return signed is null
                        ? Result<byte[]>.Failure(KeystoreError())
                        : Result<byte[]>.Success(signed);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn(LogTag, "Keystore sign operation failed: " + exception.GetType().Name);
            return Result<byte[]>.Failure(KeystoreError());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Приводит результат KeyStore.GetKey к IPrivateKey. .NET for Android может вернуть
    /// интерфейсную обёртку (IKey), поэтому используется JavaCast, а не pattern matching.
    /// </summary>
    private static IPrivateKey? TryCastPrivateKey(IKey? keyEntry)
    {
        if (keyEntry is null)
        {
            return null;
        }

        try
        {
            return keyEntry.JavaCast<IPrivateKey>();
        }
        catch (Exception exception) when (exception is InvalidCastException or Java.Lang.ClassCastException)
        {
            return null;
        }
    }

    private static KeyStore? LoadKeyStore()
    {
        var keyStore = KeyStore.GetInstance(AndroidKeyStoreProvider);
        if (keyStore is null)
        {
            return null;
        }

        keyStore.Load(null);
        return keyStore;
    }

    private Result<DeviceIdentityPublicKey> ReadIdentity(KeyStore keyStore)
    {
        if (keyStore.GetCertificate(KeyAlias) is not Java.Security.Cert.X509Certificate certificate)
        {
            return Result<DeviceIdentityPublicKey>.Failure(new Error(
                PairingErrorCodes.KeystoreUnavailable,
                _resolveString(PlatformStringKeys.SecurityKeystoreCertificateMissing)));
        }

        var encoded = certificate.PublicKey?.GetEncoded();
        if (encoded is null)
        {
            return Result<DeviceIdentityPublicKey>.Failure(new Error(
                PairingErrorCodes.KeystoreUnavailable,
                _resolveString(PlatformStringKeys.SecurityKeystorePublicKeyEmpty)));
        }

        try
        {
            return Result<DeviceIdentityPublicKey>.Success(
                DeviceIdentityPublicKey.FromSubjectPublicKeyInfo(encoded));
        }
        catch (ArgumentException)
        {
            return Result<DeviceIdentityPublicKey>.Failure(new Error(
                PairingErrorCodes.KeystoreUnavailable,
                _resolveString(PlatformStringKeys.SecurityKeystorePublicKeyUnsupported)));
        }
    }

    private static void GenerateIdentity()
    {
        var generator = KeyPairGenerator.GetInstance(KeyProperties.KeyAlgorithmEc, AndroidKeyStoreProvider)
            ?? throw new InvalidOperationException("KeyPairGenerator недоступен.");
        var builder = new KeyGenParameterSpec.Builder(
            KeyAlias,
            KeyStorePurpose.Sign | KeyStorePurpose.Verify);
        builder.SetAlgorithmParameterSpec(new ECGenParameterSpec(CurveName));
        builder.SetDigests(KeyProperties.DigestSha256);
        var spec = builder.Build();
        if (spec is null)
        {
            throw new InvalidOperationException("KeyGenParameterSpec не создан.");
        }

        generator.Initialize(spec);
        generator.GenerateKeyPair();
    }

    private Result<DeviceIdentityPublicKey> KeystoreFailure() =>
        Result<DeviceIdentityPublicKey>.Failure(KeystoreError());

    private Error KeystoreError() =>
        new(
            PairingErrorCodes.KeystoreUnavailable,
            _resolveString(PlatformStringKeys.SecurityKeystoreUnavailable));
}
