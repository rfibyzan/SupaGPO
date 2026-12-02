namespace SupaGPO.Core.Fishing;

/// <summary>
/// Reel tuning of the original macro (<c>PerfectVisualReelTuning</c>). Field names, order and
/// default values were read from the payload: names from its record <c>PrintMembers</c>
/// (0x1404EC670), defaults from its constructor (0x1404EDD40). Resilience and UsePrediction
/// are not set by the constructor; the fishing engine turns UsePrediction on (0x14051DE76).
/// </summary>
public sealed record PerfectVisualReelTuning
{
    public double EdgeBoundary { get; init; } = 0.1;
    public double CloseThreshold { get; init; } = 0.0055;
    public double PredictionStrength { get; init; } = 13;
    public double Resilience { get; init; }
    public bool EnableHardCorrection { get; init; } = true;
    public double Kp { get; init; } = 2.7;
    public double Ki { get; init; } = 0.08;
    public double Kd { get; init; } = 3.6;
    public double PdClamp { get; init; } = 48;
    public double IntegralClamp { get; init; } = 130;
    public double BarRatioFromSide { get; init; } = 0.6;
    public double CenterZoneRatio { get; init; } = 0.05;
    public double CenterPulsePeriodS { get; init; } = 0.016;
    public double CenterPulseHoldS { get; init; } = 0.013;
    public double CenterReleaseBlipS { get; init; } = 0.006;
    public double CenterWeakPeriodS { get; init; } = 0.017;
    public double CenterWeakHoldS { get; init; } = 0.01;
    public double OnThreshold { get; init; } = 3.5;
    public double OffThreshold { get; init; } = 1.4;
    public bool UsePrediction { get; init; }
    public double FishPredT { get; init; } = 0.23;
    public double BarPredT { get; init; } = 0.045;
    public double RightMoveLeadT { get; init; } = 0.16;
    public double HoldAcceleration { get; init; } = 0.62;
    public double ReleaseAcceleration { get; init; } = -0.3;
    public double MaxVelocity { get; init; } = 1.05;
    public double FishVelAlpha { get; init; } = 0.9;
    public double BarVelAlpha { get; init; } = 0.86;
    public double PositionAlpha { get; init; } = 0.98;
    public double ControlAlpha { get; init; } = 0.99;

    /// <summary>Tuning as the original fishing engine uses it.</summary>
    public static PerfectVisualReelTuning Engine { get; } = new() { UsePrediction = true };
}

/// <summary>
/// Controller input, all normalized 0..1 with 1 at the top: <see cref="Fish"/> = 1 − Goal.Position.Y.Scale,
/// <see cref="Bar"/> = 1 − Player.Position.Y.Scale, <see cref="Size"/> = Player.Size.Y.Scale.
/// </summary>
public readonly record struct VisualReelMetrics(double Fish, double Bar, double Size);

/// <summary>Controller output; <see cref="Held"/> = hold the left mouse button.</summary>
public readonly record struct VisualReelDecision(string Mode, double Error, double Control, bool Held);

/// <summary>
/// Port of the original <c>PerfectVisualReelController</c>, instruction by instruction:
/// <see cref="Decide"/> = 0x1404EB840, tracking update = 0x1404EBCD0, PID/pulse step = 0x1404EBE80,
/// <see cref="Reset"/> = 0x1404EBBC0. Holding the button moves the bar up (towards 1).
/// Time is in seconds from a monotonic clock.
/// </summary>
public sealed class PerfectVisualReelController
{
    public const double WarmupSeconds = 0.2;

    private double _lastT, _lastFish, _lastBar, _fishVel, _barVel, _filtFish, _filtBar;
    private double _control, _integral, _pulseUntil, _centerSince, _warmupUntil;
    private bool _initialized, _inCenter;
    private bool _hasPrevBar, _hasPrevFish;
    private double _prevBar, _prevFish;

    public double Control => _control;

    /// <summary>Clears all state and starts a 0.2 s warmup.</summary>
    public void Reset(double now)
    {
        _hasPrevBar = _hasPrevFish = false;
        _prevBar = _prevFish = 0;
        _initialized = false;
        _lastT = _lastFish = _lastBar = _fishVel = _barVel = _filtFish = _filtBar = 0;
        _control = _integral = _pulseUntil = 0;
        _inCenter = false;
        _centerSince = 0;
        _warmupUntil = now + WarmupSeconds;
    }

    public VisualReelDecision Decide(VisualReelMetrics m, PerfectVisualReelTuning t, double now)
    {
        double bar = m.Bar, fish = m.Fish, size = m.Size;
        if (!_hasPrevBar) { _hasPrevBar = true; _prevBar = bar; }
        if (!_hasPrevFish) { _hasPrevFish = true; _prevFish = fish; }
        double dBar = bar - _prevBar;
        _prevBar = bar;
        _prevFish = fish;
        double err = fish - bar;

        if (_warmupUntil > now)
        {
            Track(m, t, now);
            bool hold = err > Math.Max(0.015, size * 0.04);
            return new VisualReelDecision("Warmup", err, hold ? 1 : 0, hold);
        }
        if (t.EdgeBoundary > bar)
        {
            Track(m, t, now);
            return new VisualReelDecision("Edge recovery", err, 1, true);
        }
        if (bar > 1 - t.EdgeBoundary)
        {
            Track(m, t, now);
            return new VisualReelDecision("Edge recovery", err, 0, false);
        }
        if (t.EnableHardCorrection && Math.Abs(err) > t.CloseThreshold)
        {
            double predictedBar = t.PredictionStrength * (1 - t.Resilience) * dBar + bar;
            double remaining = fish - predictedBar;
            double excess = Math.Max(0, Math.Abs(err) - t.CloseThreshold);
            bool stillBehind = remaining * err > 0;
            bool closingFast = dBar * err > 0 && Math.Abs(dBar) * 8 >= excess;
            if (stillBehind && !closingFast)
            {
                Track(m, t, now);
                bool hold = err > 0;
                return new VisualReelDecision("Hard correction", err, hold ? 1 : 0, hold);
            }
        }
        return Step(m, t, now, err);
    }

    /// <summary>0x1404EBCD0: filters positions (×1000) and velocities without deciding.</summary>
    private void Track(VisualReelMetrics m, PerfectVisualReelTuning t, double now)
    {
        double f = 1000 * m.Fish, b = 1000 * m.Bar;
        if (!_initialized)
        {
            _filtFish = f; _filtBar = b; _lastFish = f; _lastBar = b; _lastT = now;
            _initialized = true;
            return;
        }
        double dt = Math.Max(0.001, now - _lastT);
        double a = PositionAlpha(t);
        _filtFish = f * a + (1 - a) * _filtFish;
        _filtBar = b * a + (1 - a) * _filtBar;
        UpdateVelocities(t, dt);
        _lastFish = _filtFish; _lastBar = _filtBar; _lastT = now;
    }

    /// <summary>0x1404EBE80: tracking, prediction, PID and the center pulse / fine tracking modes.</summary>
    private VisualReelDecision Step(VisualReelMetrics m, PerfectVisualReelTuning t, double now, double err)
    {
        double f = 1000 * m.Fish, b = 1000 * m.Bar;
        double span = Math.Max(1, 1000 * m.Size);
        double dt = _initialized ? Math.Max(0.001, now - _lastT) : 0.016;
        if (!_initialized)
        {
            _filtFish = f; _filtBar = b; _lastFish = f; _lastBar = b; _lastT = now;
            _initialized = true;
        }
        else
        {
            double a = PositionAlpha(t);
            _filtFish = f * a + (1 - a) * _filtFish;
            _filtBar = b * a + (1 - a) * _filtBar;
        }
        double ff = _filtFish, fb = _filtBar;
        double limit = UpdateVelocities(t, dt);
        _lastFish = ff; _lastBar = fb; _lastT = now;

        double e;
        if (t.UsePrediction)
        {
            double gap = ff - fb;
            double fishLimit = Math.Max(2, span * 0.18);
            double fishLead = Math.Clamp(_fishVel * t.FishPredT, -fishLimit, fishLimit);
            double accel = _control > 0 ? t.HoldAcceleration : t.ReleaseAcceleration;
            double predictedVel = Math.Clamp(accel * 1000 * t.BarPredT + _barVel, -limit, limit);
            double barLimit = Math.Max(2, span * 0.12);
            double barLead = Math.Clamp(predictedVel * t.BarPredT, -barLimit, barLimit);
            e = ((ff + fishLead * 0.25) - (fb + barLead * 0.175)) * 0.35 + gap * 0.65;
        }
        else
        {
            e = ff - fb;
        }

        if (Math.Abs(_fishVel) > 0 && Math.Sign(_fishVel) * e > -span * 0.1)
        {
            double leadLimit = Math.Max(2, span * 0.22);
            e += Math.Clamp(_fishVel * t.RightMoveLeadT, -leadLimit, leadLimit);
        }
        e += Math.Clamp(span * 0.035, 1.5, 5);
        _integral = Math.Clamp(dt * e + _integral, -t.IntegralClamp, t.IntegralClamp);

        double sideZone = span * t.BarRatioFromSide;
        double saturation = Math.Max(t.PdClamp > 0 ? t.PdClamp : 30, t.OnThreshold + 1);
        double u;
        if (sideZone > _filtFish) u = -saturation;
        else if (_filtFish > 1000 - sideZone) u = saturation;
        else
        {
            u = e * t.Kp + t.Ki * _integral + t.Kd * (_fishVel - _barVel);
            if (t.PdClamp > 0) u = Math.Clamp(u, -t.PdClamp, t.PdClamp);
        }
        _control = t.ControlAlpha * u + (1 - t.ControlAlpha) * _control;

        string mode;
        bool held;
        if (Math.Max(2, span * t.CenterZoneRatio) >= Math.Abs(e))
        {
            bool entered = !_inCenter;
            _inCenter = true;
            if (entered) _centerSince = now + 3;
            if (_centerSince > now)
            {
                mode = "Fine tracking";
                held = _control > t.OnThreshold;
            }
            else
            {
                mode = "Center pulse";
                if (_pulseUntil > now) held = false;
                else if (_control > t.OnThreshold)
                {
                    held = Math.Max(0.001, t.CenterPulseHoldS) > PositiveMod(now, t.CenterPulsePeriodS);
                    if (held) _pulseUntil = now + Math.Max(0, t.CenterReleaseBlipS);
                }
                else if (-t.OnThreshold > _control) held = false;
                else if (_control > 0)
                    held = Math.Max(0.001, t.CenterWeakHoldS) > PositiveMod(now, t.CenterWeakPeriodS);
                else held = false;
            }
        }
        else
        {
            _inCenter = false;
            mode = "Fine tracking";
            held = _control > t.OnThreshold;
        }
        return new VisualReelDecision(mode, err, _control, held);
    }

    private static double PositionAlpha(PerfectVisualReelTuning t) => Math.Clamp(t.PositionAlpha, 0.2, 0.92);

    /// <summary>Velocity filters shared by both paths; returns the velocity limit.</summary>
    private double UpdateVelocities(PerfectVisualReelTuning t, double dt)
    {
        double vFish = (_filtFish - _lastFish) / dt;
        double vBar = (_filtBar - _lastBar) / dt;
        _fishVel = vFish * t.FishVelAlpha + (1 - t.FishVelAlpha) * _fishVel;
        double barVel = vBar * t.BarVelAlpha + (1 - t.BarVelAlpha) * _barVel;
        double limit = Math.Max(1, 1000 * t.MaxVelocity);
        _barVel = Math.Clamp(barVel, -limit, limit);
        return limit;
    }

    /// <summary>0x1404EC570: <c>t mod max(0.001, period)</c>, always non-negative.</summary>
    private static double PositiveMod(double t, double period)
    {
        double p = Math.Max(0.001, period);
        double r = t % p;
        return r < 0 ? r + p : r;
    }
}
