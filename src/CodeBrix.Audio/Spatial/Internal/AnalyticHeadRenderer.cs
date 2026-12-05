using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// The analytic head model's per-source renderer (see <see cref="AnalyticHeadModel"/>). It began as
/// an earlier CodeBrix spatializer, with its constants made options and its fixed 48 kHz
/// replaced by the setup's rate; the distance law, air absorption and reverb send it carried now live
/// in the scene.
/// </summary>
internal sealed class AnalyticHeadRenderer : HrtfRenderer
{
    private struct Params
    {
        public float GainL, GainR, DelayL, DelayR, AlphaL, AlphaR, Front, Back, RearCutDb, Up, NotchDelay;

        public void Approach(in Params t, float k)
        {
            GainL += (t.GainL - GainL) * k;
            GainR += (t.GainR - GainR) * k;
            DelayL += (t.DelayL - DelayL) * k;
            DelayR += (t.DelayR - DelayR) * k;
            AlphaL += (t.AlphaL - AlphaL) * k;
            AlphaR += (t.AlphaR - AlphaR) * k;
            Front += (t.Front - Front) * k;
            Back += (t.Back - Back) * k;
            RearCutDb += (t.RearCutDb - RearCutDb) * k;
            Up += (t.Up - Up) * k;
            NotchDelay += (t.NotchDelay - NotchDelay) * k;
        }
    }

    private readonly int sampleRate;
    private readonly float headRadius;
    private readonly float speedOfSound;
    private readonly double smoothingSeconds;
    private readonly RearCue rear;
    private readonly float notchDepth;
    private readonly float notchCentreHz;
    private readonly float notchSpanHz;
    private readonly float alphaMin;
    private readonly float thetaMin;
    private readonly float colouring;
    private readonly bool nearField;
    private readonly float nearFieldMinimum;
    private readonly int baseDelay;
    private readonly float shadowFeedback;
    private readonly float shadowW2;
    private readonly float shadowK;

    private Params current;
    private bool started;
    private readonly BiquadSection[] eq = new BiquadSection[4];
    private readonly BiquadCoefficients[] eqFrom = new BiquadCoefficients[4];
    private readonly BiquadCoefficients[] eqTo = new BiquadCoefficients[4];
    private readonly float[] eqState = new float[4];
    private readonly FractionalDelayLine pinna;
    private readonly FractionalDelayLine delay;
    private FirstOrderSection shadowL;
    private FirstOrderSection shadowR;

    public AnalyticHeadRenderer(AnalyticHeadModelOptions options, int sampleRate)
    {
        this.sampleRate = sampleRate;
        headRadius = options.HeadRadius;
        speedOfSound = options.SpeedOfSound;
        smoothingSeconds = options.SmoothingSeconds;
        rear = options.RearCue;
        notchDepth = options.PinnaNotchDepth;
        notchCentreHz = options.PinnaNotchCentreHz;
        notchSpanHz = options.PinnaNotchSpanHz;
        alphaMin = options.ShadowMinimumAlpha;
        thetaMin = options.ShadowMinimumAngleDegrees / 180f * MathF.PI;
        colouring = options.ColouringStrength;
        nearField = options.NearFieldEarLevels;
        nearFieldMinimum = options.NearFieldMinimumDistance;

        float maxItdFrames = AnalyticHeadModel.WoodworthItdSeconds(MathF.PI / 2f, headRadius, speedOfSound) * sampleRate;
        baseDelay = (int)MathF.Ceiling(maxItdFrames / 2f) + 4;
        delay = new FractionalDelayLine(2 * baseDelay + 4);
        float lowestNotch = MathF.Max(notchCentreHz - notchSpanHz, 100f);
        pinna = new FractionalDelayLine((int)MathF.Ceiling(sampleRate / (2f * lowestNotch)) + 4);

        shadowW2 = 2f * speedOfSound / headRadius;
        shadowK = 2f * sampleRate;
        shadowFeedback = (shadowW2 - shadowK) / (shadowW2 + shadowK);
        Reset();
    }

    public override int LatencyFrames => baseDelay;

    public override void Reset()
    {
        current = default;
        started = false;
        for (int k = 0; k < 4; k++)
        {
            eq[k] = default;
            eq[k].SetCoefficients(BiquadCoefficients.Identity);
            eqState[k] = float.NaN;
        }
        EqCoefficients(0f, 0f, 0f, 0f, eqFrom);
        Array.Copy(eqFrom, eqTo, 4);
        pinna.Clear();
        delay.Clear();
        shadowL = new FirstOrderSection { A1 = shadowFeedback };
        shadowR = shadowL;
    }

    public override void Process(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right)
    {
        int n = input.Length;
        if (n == 0)
        {
            return;
        }

        Params goal = Target(target);
        Params previous = current;
        if (started)
        {
            current.Approach(goal, SpatialDsp.SmoothingStep(n, smoothingSeconds, sampleRate));
        }
        else
        {
            current = goal;
            previous = goal;
            started = true;
        }
        Params p0 = previous;
        Params p1 = current;

        float e0 = p1.Front, e1 = p1.Back, e2 = p1.RearCutDb / 8f, e3 = p1.Up;
        Array.Copy(eqTo, eqFrom, 4);
        if (Changed(e0, eqState[0]) || Changed(e1, eqState[1]) || Changed(e2, eqState[2]) || Changed(e3, eqState[3]))
        {
            EqCoefficients(e0, e1, p1.RearCutDb, e3, eqTo);
            eqState[0] = e0;
            eqState[1] = e1;
            eqState[2] = e2;
            eqState[3] = e3;
        }
        bool eqMoving = !(eqFrom[0] == eqTo[0] && eqFrom[1] == eqTo[1] && eqFrom[2] == eqTo[2] && eqFrom[3] == eqTo[3]);
        (float B0, float B1) sl0 = Shadow(p0.AlphaL), sl1 = Shadow(p1.AlphaL);
        (float B0, float B1) sr0 = Shadow(p0.AlphaR), sr1 = Shadow(p1.AlphaR);
        float notchScale = 1f / (1f + notchDepth);

        float invN = 1f / n;
        for (int i = 0; i < n; i++)
        {
            float t = (i + 1) * invN;
            float x = input[i];
            for (int k = 0; k < 4; k++)
            {
                if (eqMoving || i == 0)
                {
                    eq[k].SetCoefficients(BiquadCoefficients.Lerp(eqFrom[k], eqTo[k], t));
                }
                x = eq[k].Process(x);
            }
            float notched = x;
            if (notchDepth > 0f)
            {
                pinna.Push(x);
                notched = (x + notchDepth * pinna.Read(p0.NotchDelay + (p1.NotchDelay - p0.NotchDelay) * t)) * notchScale;
            }
            delay.Push(notched);
            float l = delay.Read(p0.DelayL + (p1.DelayL - p0.DelayL) * t);
            float r = delay.Read(p0.DelayR + (p1.DelayR - p0.DelayR) * t);
            shadowL.B0 = sl0.B0 + (sl1.B0 - sl0.B0) * t;
            shadowL.B1 = sl0.B1 + (sl1.B1 - sl0.B1) * t;
            shadowR.B0 = sr0.B0 + (sr1.B0 - sr0.B0) * t;
            shadowR.B1 = sr0.B1 + (sr1.B1 - sr0.B1) * t;
            left[i] += shadowL.Process(l) * (p0.GainL + (p1.GainL - p0.GainL) * t);
            right[i] += shadowR.Process(r) * (p0.GainR + (p1.GainR - p0.GainR) * t);
        }
    }

    // The parameters for a source at a direction and distance (head coordinates).
    private Params Target(in HrtfRenderParameters target)
    {
        Vector3 u = target.Direction;
        float d = MathF.Max(target.Distance, 0.05f);
        float psi = MathF.Asin(Math.Clamp(u.X, -1f, 1f));
        float itd = AnalyticHeadModel.WoodworthItdSeconds(psi, headRadius, speedOfSound) * sampleRate;
        float thetaR = MathF.Acos(Math.Clamp(u.X, -1f, 1f));
        float thetaL = MathF.Acos(Math.Clamp(-u.X, -1f, 1f));
        float forward = -u.Z;
        float elevation = MathF.Asin(Math.Clamp(u.Y, -1f, 1f));
        float notchHz = notchCentreHz + notchSpanHz * Math.Clamp(elevation / (MathF.PI / 3f), -1f, 1f);
        float b = Math.Clamp(-forward, 0f, 1f);
        float rearWeight = b * MathF.Sqrt(b);
        float rearGain = SpatialDsp.DbToGain(-rear.LevelDb * rearWeight);

        float nearL = 1f;
        float nearR = 1f;
        if (nearField)
        {
            Vector3 rel = u * d;
            var ear = new Vector3(headRadius, 0f, 0f);
            float centre = MathF.Max(d, nearFieldMinimum);
            nearR = centre / MathF.Max(Vector3.Distance(rel, ear), nearFieldMinimum);
            nearL = centre / MathF.Max(Vector3.Distance(rel, -ear), nearFieldMinimum);
        }

        return new Params
        {
            GainL = nearL * rearGain,
            GainR = nearR * rearGain,
            DelayL = baseDelay + itd * 0.5f,
            DelayR = baseDelay - itd * 0.5f,
            AlphaL = ShadowAlpha(thetaL),
            AlphaR = ShadowAlpha(thetaR),
            Front = MathF.Max(forward, 0f) * colouring,
            Back = MathF.Max(-forward, 0f) * colouring,
            RearCutDb = rear.HighCutDb * rearWeight,
            Up = MathF.Max(u.Y, 0f) * colouring,
            NotchDelay = sampleRate / (2f * notchHz),
        };
    }

    // For tests: the target left-minus-right delay (frames) and the shadow alphas for a direction.
    internal float InterauralDelayFrames(in HrtfRenderParameters target)
    {
        Params p = Target(target);
        return p.DelayL - p.DelayR;
    }

    internal (float Left, float Right) ShadowAlphas(in HrtfRenderParameters target)
    {
        Params p = Target(target);
        return (p.AlphaL, p.AlphaR);
    }

    // Brown and Duda's head-shadow parameter for the angle between the source and the ear's axis:
    // 2 facing the ear, alphaMin at thetaMin.
    private float ShadowAlpha(float theta) =>
        (1f + alphaMin / 2f) + (1f - alphaMin / 2f) * MathF.Cos(theta / thetaMin * MathF.PI);

    // The bilinear transform of (1 + alpha s / (2 w0)) / (1 + s / (2 w0)), w0 = c / a.
    private (float B0, float B1) Shadow(float alpha)
    {
        float norm = 1f / (shadowW2 + shadowK);
        return ((shadowW2 + alpha * shadowK) * norm, (shadowW2 - alpha * shadowK) * norm);
    }

    private void EqCoefficients(float front, float back, float rearCutDb, float up, BiquadCoefficients[] into)
    {
        into[0] = BiquadCoefficients.Design(BiquadKind.Peak, 2.5f * front, 3_500f, 1.2f, sampleRate);
        into[1] = BiquadCoefficients.Design(BiquadKind.Peak, 2f * back, 1_100f, 1f, sampleRate);
        into[2] = BiquadCoefficients.Design(BiquadKind.HighShelf, -rearCutDb, 2_000f, 0.7f, sampleRate);
        into[3] = BiquadCoefficients.Design(BiquadKind.Peak, 4f * up, 7_500f, 1.5f, sampleRate);
    }

    private static bool Changed(float a, float b) => MathF.Abs(a - b) >= 1e-4f || float.IsNaN(b);
}
