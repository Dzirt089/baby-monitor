using BabyMonitor.Application.Abstractions.Audio;

namespace BabyMonitor.Application.Tests.Audio;

/// <summary>
/// Контракт параметров захвата: профиль audio source по умолчанию VoiceCommunication (поведение
/// до device-замеров F09 не меняется), Microphone сохраняется, невалидное значение enum
/// отклоняется с <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
public sealed class AudioCaptureOptionsTests
{
    [Fact]
    public void По_умолчанию_profile_VoiceCommunication()
    {
        var options = new AudioCaptureOptions();

        Assert.Equal(AudioCaptureProfile.VoiceCommunication, options.Profile);
    }

    [Fact]
    public void Profile_Microphone_сохраняется()
    {
        var options = new AudioCaptureOptions(profile: AudioCaptureProfile.Microphone);

        Assert.Equal(AudioCaptureProfile.Microphone, options.Profile);
    }

    [Theory]
    [InlineData((AudioCaptureProfile)(-1))]
    [InlineData((AudioCaptureProfile)2)]
    [InlineData((AudioCaptureProfile)int.MaxValue)]
    public void Некорректный_profile_бросает(AudioCaptureProfile profile)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new AudioCaptureOptions(profile: profile));

        Assert.Equal("profile", exception.ParamName);
    }
}
