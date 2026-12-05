using System;
using System.Threading;
using CodeBrix.Audio.Synth.DecentSampler;
using CodeBrix.Audio.Synth.DecentSampler.Effects;
using CodeBrix.Audio.Synth.DecentSampler.Engine;
using CodeBrix.Audio.Tests.Frozen;
using CodeBrix.Audio.Tests.Synth.DecentSampler.Engine;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth.DecentSampler.Effects;

/// <summary>
/// The bit-identity fence for <see cref="DecentSamplerConvolutionEffect"/>: the live effect against a
/// frozen copy of the code it held before its partitioned convolution moved into the one shared reverb
/// implementation.
/// </summary>
/// <remarks>
/// Both run on the same machine, from the same parsed element and the same impulse-response file, so
/// they must produce the same bits. The frozen copy runs on the live public FFT - this fence is about
/// the MERGE; the transform has its own (FftProcessorFrozenCopyTests).
/// </remarks>
public class DecentSamplerConvolutionEffectFrozenCopyTests
{
    [Theory]
    [InlineData("short", "1.0", 64, 44100)]
    [InlineData("short", "0.25", 64, 44100)]
    [InlineData("partitions", "1.0", 64, 44100)]
    [InlineData("partitions", "0.6", 128, 48000)]
    [InlineData("long", "0.5", 64, 44100)]
    [InlineData("long", "1.0", 256, 96000)]
    [InlineData("long", "0.0", 100, 44100)]
    [InlineData("stereo", "0.8", 64, 44100)]
    [InlineData("stereo", "1.0", 37, 22050)]
    [InlineData("resampled-down", "1.0", 64, 44100)]
    [InlineData("resampled-up", "0.7", 64, 48000)]
    public void the_live_effect_renders_the_frozen_copys_bits(string response, string mix, int blockSize, int sampleRate)
    {
        //Arrange
        using var world = new World(response);
        var (live, frozen) = world.Pair(mix, blockSize, sampleRate);
        var input = FenceSignals.Make("music", sampleRate, sampleRate, seed: 9);

        //Act
        var liveOut = Run(live, input, blockSize);
        var frozenOut = Run(frozen, input, blockSize);

        //Assert
        ((DecentSamplerConvolutionEffect)live).PartitionCount.Should().Be(((FrozenDecentSamplerConvolutionEffect)frozen).PartitionCount);
        ((DecentSamplerConvolutionEffect)live).Problems.Should().Equal(((FrozenDecentSamplerConvolutionEffect)frozen).Problems);
        FenceSignals.ShouldBeBitIdentical(liveOut.Left, frozenOut.Left, "the left output");
        FenceSignals.ShouldBeBitIdentical(liveOut.Right, frozenOut.Right, "the right output");
    }

    [Theory]
    [InlineData("impulse")]
    [InlineData("noise")]
    [InlineData("music")]
    public void uneven_calls_and_a_reset_render_the_frozen_copys_bits(string kind)
    {
        //Arrange - frames shorter and longer than the block, which the effect pads and splits.
        using var world = new World("partitions");
        var (live, frozen) = world.Pair("0.9", 64, 44100);
        var input = FenceSignals.Make(kind, 44100, 44100, seed: 21);

        //Act
        var liveOut = RunUneven(live, input);
        var frozenOut = RunUneven(frozen, input);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut.Left, frozenOut.Left, "the left output");
        FenceSignals.ShouldBeBitIdentical(liveOut.Right, frozenOut.Right, "the right output");
    }

    [Fact]
    public void rebinding_the_impulse_response_renders_the_frozen_copys_bits()
    {
        //Arrange
        using var world = new World("short");
        world.Fixtures.WriteRawWav("Samples/other.wav", Decaying(700, 5));
        var (live, frozen) = world.Pair("1.0", 64, 44100);
        var input = FenceSignals.Make("noise", 44100 / 2, 44100, seed: 4);

        //Act - both notice the new path, load it on the thread pool, and are waited for.
        var before = (Run(live, input, 64), Run(frozen, input, 64));
        live.TrySetParameter("FX_IR_FILE", "Samples/other.wav");
        frozen.TrySetParameter("FX_IR_FILE", "Samples/other.wav");
        var during = (Run(live, input, 64), Run(frozen, input, 64));
        WaitFor(() => ((DecentSamplerConvolutionEffect)live).IsLoading);
        WaitFor(() => ((FrozenDecentSamplerConvolutionEffect)frozen).IsLoading);
        var after = (Run(live, input, 64), Run(frozen, input, 64));

        //Assert - the block the change was noticed in can race the load, so it is not compared.
        FenceSignals.ShouldBeBitIdentical(before.Item1.Left, before.Item2.Left, "the output before the rebind");
        during.Item1.Left.Length.Should().Be(during.Item2.Left.Length);
        ((DecentSamplerConvolutionEffect)live).ImpulsePath.Should().Be("Samples/other.wav");
        ((FrozenDecentSamplerConvolutionEffect)frozen).ImpulsePath.Should().Be("Samples/other.wav");
        FenceSignals.ShouldBeBitIdentical(after.Item1.Left, after.Item2.Left, "the left output after the rebind");
        FenceSignals.ShouldBeBitIdentical(after.Item1.Right, after.Item2.Right, "the right output after the rebind");
    }

    [Fact]
    public void a_missing_response_reports_and_passes_through_as_the_frozen_copy_does()
    {
        //Arrange
        using var world = new World("short");
        var (live, frozen) = world.Pair("1.0", 64, 44100, irFile: "Samples/not-here.wav");
        var input = FenceSignals.Make("noise", 4096, 44100);

        //Act
        var liveOut = Run(live, input, 64);
        var frozenOut = Run(frozen, input, 64);

        //Assert
        ((DecentSamplerConvolutionEffect)live).Problems.Should().Equal(((FrozenDecentSamplerConvolutionEffect)frozen).Problems);
        ((DecentSamplerConvolutionEffect)live).PartitionCount.Should().Be(0);
        FenceSignals.ShouldBeBitIdentical(liveOut.Left, frozenOut.Left, "the left output");
    }

    private static (float[] Left, float[] Right) Run(IInstrumentEffect effect, float[] input, int blockSize)
    {
        var left = new float[input.Length];
        var right = new float[input.Length];
        var blockLeft = new float[blockSize];
        var blockRight = new float[blockSize];

        for (var offset = 0; offset < input.Length; offset += blockSize)
        {
            var frames = Math.Min(blockSize, input.Length - offset);

            Array.Clear(blockLeft, 0, blockSize);
            Array.Clear(blockRight, 0, blockSize);
            Array.Copy(input, offset, blockLeft, 0, frames);
            for (var i = 0; i < frames; i++)
            {
                blockRight[i] = input[offset + i] * -0.75f;
            }

            effect.Process(blockLeft, blockRight, frames);

            Array.Copy(blockLeft, 0, left, offset, frames);
            Array.Copy(blockRight, 0, right, offset, frames);
        }

        return (left, right);
    }

    private static (float[] Left, float[] Right) RunUneven(IInstrumentEffect effect, float[] input)
    {
        int[] sizes = [64, 13, 200, 64, 1, 127, 64, 300];
        var left = new float[input.Length];
        var right = new float[input.Length];
        var blockLeft = new float[512];
        var blockRight = new float[512];
        var offset = 0;
        var step = 0;

        while (offset < input.Length)
        {
            var frames = Math.Min(sizes[step % sizes.Length], input.Length - offset);

            if (step == 40)
            {
                effect.Reset();
            }

            Array.Copy(input, offset, blockLeft, 0, frames);
            Array.Copy(input, offset, blockRight, 0, frames);

            effect.Process(blockLeft, blockRight, frames);

            Array.Copy(blockLeft, 0, left, offset, frames);
            Array.Copy(blockRight, 0, right, offset, frames);

            offset += frames;
            step++;
        }

        return (left, right);
    }

    private static void WaitFor(Func<bool> loading)
    {
        for (var i = 0; i < 1000 && loading(); i++)
        {
            Thread.Sleep(5);
        }
    }

    private static float[] Decaying(int length, int seed)
    {
        var noise = FenceSignals.Noise(length, seed);
        for (var i = 0; i < length; i++)
        {
            noise[i] *= (float)Math.Exp(-i / (length / 5.0));
        }

        return noise;
    }

    // A one-preset library with the impulse responses beside it, and a live and a frozen effect built
    // from it the same way.
    private sealed class World : IDisposable
    {
        private readonly DecentSamplerInstrument _instrument;

        public World(string response)
        {
            Fixtures = DecentSamplerEngineFixtures.Create();

            switch (response)
            {
                case "short":
                    Fixtures.WriteRawWav("Samples/ir.wav", [0.5f, -0.25f, 0.125f, 0f, 0.0625f]);
                    break;
                case "partitions":
                    Fixtures.WriteRawWav("Samples/ir.wav", Decaying(64 * 3 + 21, 1));
                    break;
                case "long":
                    Fixtures.WriteRawWav("Samples/ir.wav", Decaying(44100, 2));
                    break;
                case "stereo":
                    Fixtures.WriteStereoImpulseWav("Samples/ir.wav", Decaying(3000, 3), Decaying(2500, 4));
                    break;
                case "resampled-down":
                    Fixtures.WriteSineWav("Samples/ir.wav", 1234.5, 0.3f, 4000, 96000);
                    break;
                case "resampled-up":
                    Fixtures.WriteSineWav("Samples/ir.wav", 432.1, 0.3f, 1500, 22050);
                    break;
                default:
                    throw new ArgumentException(response);
            }

            Fixtures.WriteConstantWav("Samples/note.wav", 0.5f, 1000);

            _instrument = Fixtures.LoadPreset("""
                <DecentSampler>
                  <groups>
                    <group>
                      <sample path="Samples/note.wav" rootNote="60" loNote="60" hiNote="60" />
                    </group>
                  </groups>
                </DecentSampler>
                """);
        }

        public DecentSamplerEngineFixtures Fixtures { get; }

        public (IInstrumentEffect Live, IInstrumentEffect Frozen) Pair(
            string mix, int blockSize, int sampleRate, string irFile = "Samples/ir.wav")
        {
            var xml = $"<effect type=\"convolution\" mix=\"{mix}\" irFile=\"{irFile}\" />";

            var live = new DecentSamplerConvolutionEffect(Context(xml, blockSize, sampleRate));
            var frozen = new FrozenDecentSamplerConvolutionEffect(Context(xml, blockSize, sampleRate));

            live.Prepare(sampleRate);
            frozen.Prepare(sampleRate);

            return (live, frozen);
        }

        public void Dispose()
        {
            _instrument.Dispose();
            Fixtures.Dispose();
        }

        private EffectContext Context(string xml, int blockSize, int sampleRate) =>
            new EffectContext(
                _instrument, DecentSamplerEffectHarness.Element(xml), sampleRate,
                DecentSamplerEffectPlacement.Instrument, -1, blockSize, null);
    }
}
