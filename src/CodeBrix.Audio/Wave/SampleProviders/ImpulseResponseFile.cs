using System;
using System.IO;
using CodeBrix.Audio.Engine.Acoustics;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// Loads an impulse response from an audio file for an acoustic location's convolution mode
/// (<see cref="AcousticLocation.FromImpulseResponse(string, AcousticImpulseResponse, float?)"/>).
/// </summary>
/// <remarks>
/// Any format <see cref="SampleBuffer.FromFile"/> reads (WAV, MP3, FLAC, Ogg Vorbis...). A mono file
/// gives a mono response; a stereo file a stereo one; a file with more channels uses its first two.
/// Load it on a control thread: it reads and decodes the whole file. No impulse responses ship with
/// the library - this is for the application's own.
/// </remarks>
public static class ImpulseResponseFile
{
    /// <summary>Loads a response.</summary>
    /// <param name="fileName">The file.</param>
    /// <returns>The response (its <see cref="AcousticImpulseResponse.SourcePath"/> is the full path).</returns>
    /// <exception cref="ArgumentException">The file name is null or blank, or the file is silent, empty or too long.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    public static AcousticImpulseResponse Load(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("A file name is required.", nameof(fileName));
        }

        var full = Path.GetFullPath(fileName);
        var buffer = SampleBuffer.FromFile(full);
        var samples = buffer.Samples.Span;
        int channels = buffer.Channels;
        int frames = buffer.FrameCount;

        var left = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            left[i] = samples[i * channels];
        }

        if (channels == 1)
        {
            return AcousticImpulseResponse.FromSamples(left, buffer.SampleRate, full);
        }

        var right = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            right[i] = samples[i * channels + 1];
        }

        return AcousticImpulseResponse.FromSamples(left, right, buffer.SampleRate, full);
    }
}
