using System;

// ReSharper disable once CheckNamespace
namespace CodeBrix.Audio.Synth; //was previously: MeltySynth

internal sealed class Voice
{
    private readonly SoundFontSynthesizer synthesizer;

    private readonly VolumeEnvelope volEnv;
    private readonly ModulationEnvelope modEnv;

    private readonly Lfo vibLfo;
    private readonly Lfo modLfo;

    private readonly Oscillator oscillator;
    private readonly BiQuadFilter filter;

    private readonly float[] block;

    // A sudden change in the mix gain will cause pop noise.
    // To avoid this, we save the mix gain of the previous block,
    // and smooth out the gain if the gap between the current and previous gain is too large.
    // The actual smoothing process is done in the WriteBlock method of the SoundFontSynthesizer class.

    private float previousMixGainLeft;
    private float previousMixGainRight;
    private float currentMixGainLeft;
    private float currentMixGainRight;

    private float previousReverbSend;
    private float previousChorusSend;
    private float currentReverbSend;
    private float currentChorusSend;

    private int exclusiveClass;
    private int channel;
    private int key;
    private int velocity;

    private float noteGain;

    private float cutoff;
    private float resonance;

    private float vibLfoToPitch;
    private float modLfoToPitch;
    private float modEnvToPitch;

    private int modLfoToCutoff;
    private int modEnvToCutoff;
    private bool dynamicCutoff;

    private float modLfoToVolume;
    private bool dynamicVolume;

    private float instrumentPan;
    private float instrumentReverb;
    private float instrumentChorus;

    // Some instruments require fast cutoff change, which can cause pop noise.
    // This is used to smooth out the cutoff frequency.
    private float smoothedCutoff;

    // The MPE pitch offset this voice last read, in semitones. A newer note on the same member
    // channel takes the channel's expression, and this voice then keeps the bend it had at that
    // moment for the rest of its life - the MPE rule for a controller that reuses a channel while
    // the older note is still sounding.
    private float mpePitchSemitones;

    private VoiceState voiceState;
    private int voiceLength;

    internal Voice(SoundFontSynthesizer synthesizer)
    {
        this.synthesizer = synthesizer;

        volEnv = new VolumeEnvelope(synthesizer);
        modEnv = new ModulationEnvelope(synthesizer);

        vibLfo = new Lfo(synthesizer);
        modLfo = new Lfo(synthesizer);

        oscillator = new Oscillator(synthesizer);
        filter = new BiQuadFilter(synthesizer);

        block = new float[synthesizer.BlockSize];
    }

    public void Start(RegionPair region, int channel, int key, int velocity)
    {
        this.exclusiveClass = region.ExclusiveClass;
        this.channel = channel;
        this.key = key;
        this.velocity = velocity;

        if (velocity > 0)
        {
            // According to the Polyphone's implementation, the initial attenuation should be reduced to 40%.
            // I'm not sure why, but this indeed improves the loudness variability.
            var sampleAttenuation = 0.4F * region.InitialAttenuation;
            var filterAttenuation = 0.5F * region.InitialFilterQ;
            var decibels = 2 * SoundFontMath.LinearToDecibels(velocity / 127F) - sampleAttenuation - filterAttenuation;
            noteGain = SoundFontMath.DecibelsToLinear(decibels);
        }
        else
        {
            noteGain = 0F;
        }

        cutoff = region.InitialFilterCutoffFrequency;
        resonance = SoundFontMath.DecibelsToLinear(region.InitialFilterQ);

        vibLfoToPitch = 0.01F * region.VibratoLfoToPitch;
        modLfoToPitch = 0.01F * region.ModulationLfoToPitch;
        modEnvToPitch = 0.01F * region.ModulationEnvelopeToPitch;

        modLfoToCutoff = region.ModulationLfoToFilterCutoffFrequency;
        modEnvToCutoff = region.ModulationEnvelopeToFilterCutoffFrequency;
        dynamicCutoff = modLfoToCutoff != 0 || modEnvToCutoff != 0;

        modLfoToVolume = region.ModulationLfoToVolume;
        dynamicVolume = modLfoToVolume > 0.05F;

        instrumentPan = Math.Clamp(region.Pan, -50F, 50F);
        instrumentReverb = 0.01F * region.ReverbEffectsSend;
        instrumentChorus = 0.01F * region.ChorusEffectsSend;

        volEnv.Start(region, key, velocity);
        modEnv.Start(region, key, velocity);
        vibLfo.StartVibrato(region, key, velocity);
        modLfo.StartModulation(region, key, velocity);
        oscillator.Start(synthesizer.SoundFont.WaveDataArray, region);
        filter.ClearBuffer();
        filter.SetLowPassFilter(cutoff, resonance);

        smoothedCutoff = cutoff;
        mpePitchSemitones = synthesizer.MpeZoneActive ? synthesizer.ChannelPitch(channel) : 0F;

        voiceState = VoiceState.Playing;
        voiceLength = 0;
    }

    public void End()
    {
        if (voiceState == VoiceState.Playing)
        {
            voiceState = VoiceState.ReleaseRequested;
        }
    }

    public void Kill()
    {
        noteGain = 0F;
    }

    public bool Process()
    {
        // The note's own gain is only part of what reaches the output, so a soft velocity is held to
        // the mix floor rather than the envelope's NonAudible - which ended very soft notes before
        // they sounded. A killed voice's zero gain still ends it here.
        if (noteGain < SoundFontMath.MixGainFloor)
        {
            return false;
        }

        var channelInfo = synthesizer.Channels[channel];
        var mpeActive = synthesizer.MpeZoneActive;

        ReleaseIfNecessary();

        if (!volEnv.Process())
        {
            return false;
        }

        modEnv.Process();
        vibLfo.Process();
        modLfo.Process();

        var modulationCents = synthesizer.ChannelModulation(channel);
        if (mpeActive)
        {
            // The SoundFont default modulator set routes channel pressure to vibrato depth beside
            // the modulation wheel, which is how a finger leaning into a key adds vibrato.
            modulationCents += synthesizer.PressureVibratoCents(channel, key);
        }

        var vibPitchChange = (0.01F * modulationCents + vibLfoToPitch) * vibLfo.Value;
        var modPitchChange = modLfoToPitch * modLfo.Value + modEnvToPitch * modEnv.Value;

        float channelPitchChange;
        if (mpeActive)
        {
            if (synthesizer.OwnsChannelExpression(channel, key))
            {
                mpePitchSemitones = synthesizer.ChannelPitch(channel);
            }

            channelPitchChange = mpePitchSemitones;
        }
        else
        {
            channelPitchChange = channelInfo.Tune + channelInfo.PitchBend;
        }

        var pitch = key + vibPitchChange + modPitchChange + channelPitchChange;
        if (!oscillator.Process(block, pitch))
        {
            return false;
        }

        if (dynamicCutoff)
        {
            var cents = modLfoToCutoff * modLfo.Value + modEnvToCutoff * modEnv.Value;
            var factor = SoundFontMath.CentsToMultiplyingFactor(cents);
            var newCutoff = factor * cutoff;

            // The cutoff change is limited within x0.5 and x2 to reduce pop noise.
            var lowerLimit = 0.5F * smoothedCutoff;
            var upperLimit = 2F * smoothedCutoff;
            smoothedCutoff = Math.Clamp(newCutoff, lowerLimit, upperLimit);

            filter.SetLowPassFilter(smoothedCutoff, resonance);
        }
        filter.Process(block);

        previousMixGainLeft = currentMixGainLeft;
        previousMixGainRight = currentMixGainRight;
        previousReverbSend = currentReverbSend;
        previousChorusSend = currentChorusSend;

        // According to the GM spec, the following value should be squared.
        var ve = synthesizer.ChannelVolume(channel) * synthesizer.ChannelExpression(channel);
        var channelGain = ve * ve;

        var mixGain = noteGain * channelGain * volEnv.Value;
        if (dynamicVolume)
        {
            var decibels = modLfoToVolume * modLfo.Value;
            mixGain *= SoundFontMath.DecibelsToLinear(decibels);
        }

        var angle = (MathF.PI / 200F) * (synthesizer.ChannelPan(channel) + instrumentPan + 50F);
        if (angle <= 0F)
        {
            currentMixGainLeft = mixGain;
            currentMixGainRight = 0F;
        }
        else if (angle >= SoundFontMath.HalfPi)
        {
            currentMixGainLeft = 0F;
            currentMixGainRight = mixGain;
        }
        else
        {
            currentMixGainLeft = mixGain * MathF.Cos(angle);
            currentMixGainRight = mixGain * MathF.Sin(angle);
        }

        currentReverbSend = Math.Clamp(synthesizer.ChannelReverbSend(channel) + instrumentReverb, 0F, 1F);
        currentChorusSend = Math.Clamp(synthesizer.ChannelChorusSend(channel) + instrumentChorus, 0F, 1F);

        if (voiceLength == 0)
        {
            previousMixGainLeft = currentMixGainLeft;
            previousMixGainRight = currentMixGainRight;
            previousReverbSend = currentReverbSend;
            previousChorusSend = currentChorusSend;
        }

        voiceLength += synthesizer.BlockSize;

        return true;
    }

    private void ReleaseIfNecessary()
    {
        if (voiceLength < synthesizer.MinimumVoiceDuration)
        {
            return;
        }

        // A zone master's sustain pedal holds every note in its zone, which is how a performance's
        // global pedal arrives.
        if (voiceState == VoiceState.ReleaseRequested && !synthesizer.ChannelHoldPedal(channel))
        {
            volEnv.Release();
            modEnv.Release();
            oscillator.Release();

            voiceState = VoiceState.Released;
        }
    }

    public float Priority
    {
        get
        {
            if (noteGain < SoundFontMath.MixGainFloor)
            {
                return 0F;
            }
            else
            {
                return volEnv.Priority;
            }
        }
    }

    public float[] Block => block;

    public float PreviousMixGainLeft => previousMixGainLeft;
    public float PreviousMixGainRight => previousMixGainRight;
    public float CurrentMixGainLeft => currentMixGainLeft;
    public float CurrentMixGainRight => currentMixGainRight;

    public float PreviousReverbSend => previousReverbSend;
    public float PreviousChorusSend => previousChorusSend;
    public float CurrentReverbSend => currentReverbSend;
    public float CurrentChorusSend => currentChorusSend;

    public int ExclusiveClass => exclusiveClass;
    public int Channel => channel;
    public int Key => key;
    public int Velocity => velocity;

    public int VoiceLength => voiceLength;



    private enum VoiceState
    {
        Playing,
        ReleaseRequested,
        Released
    }
}
