using HeliumTranscribe.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Decodes wav/mp3/m4a/flac/ogg (whatever Windows Media Foundation supports)
/// to 16 kHz mono float samples, the format both engines want.
/// Runs on a background thread; the UI never blocks on it.
/// </summary>
public sealed class AudioDecoder : IAudioDecoder
{
    public Task<DecodedAudio> DecodeAsync(string path, CancellationToken ct) =>
        Task.Run(() =>
        {
            using var reader = new MediaFoundationReader(path);
            ISampleProvider provider = reader.ToSampleProvider();
            if (provider.WaveFormat.Channels > 1)
                provider = new StereoToMonoSampleProvider(provider)
                {
                    LeftVolume = 0.5f,
                    RightVolume = 0.5f
                };
            if (provider.WaveFormat.SampleRate != 16000)
                provider = new WdlResamplingSampleProvider(provider, 16000);

            var samples = new List<float>(16000 * 60);
            var buffer = new float[16000];
            int read;
            while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                samples.AddRange(buffer.Take(read));
            }
            var array = samples.ToArray();
            return new DecodedAudio(array, 16000,
                TimeSpan.FromSeconds(array.Length / 16000.0));
        }, ct);
}
