namespace Sigil.Sound;

internal static class GeneratorTime
{
    public const double MinStepBeats = 0.03125;
    public const double MaxStepBeats = 16.0;
    public const double DefaultStepBeats = 0.25;
    public const double PhaseEpsilon = 1e-9;

    public static double ClampStepBeats(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinStepBeats, MaxStepBeats) : DefaultStepBeats;

    public static double AutoReleaseBeats(double stepBeats) => Math.Min(stepBeats * 0.5, 0.25);
}

/// <summary>Emits a single note every <paramref name="stepBeats"/> beats on the host grid.</summary>
internal sealed class PulseStage(Func<double> stepBeats, int pitch, float velocity) : NoteStage
{
    private readonly ScheduledQueue _queue = new();
    private double _phase;
    private double _lastGrid = double.NaN;
    private bool _started;
    private long _nextId = 1L << 61;

    protected override void Compute(in BlockTime time)
    {
        while (_queue.TryTake(time.ElapsedEnd, out var item))
            ReleaseOwner(item.Owner);

        if (!time.GridRunning)
            return;

        if (!_started || time.Grid < _lastGrid - GeneratorTime.PhaseEpsilon || time.Grid - _lastGrid > 0.5)
        {
            _phase = 0;
            _started = true;
            _lastGrid = time.Grid;
            double firstStep = GeneratorTime.ClampStepBeats(stepBeats());
            Trigger(time.Elapsed, firstStep);
        }

        double delta = Math.Max(0.0, time.GridEnd - _lastGrid);
        _lastGrid = time.GridEnd;
        if (delta <= 0)
            return;

        double step = GeneratorTime.ClampStepBeats(stepBeats());
        _phase += delta / step;
        while (_phase + GeneratorTime.PhaseEpsilon >= 1.0)
        {
            _phase -= 1.0;
            Trigger(time.Elapsed, step);
        }
    }

    private void Trigger(double elapsed, double step)
    {
        long id = ++_nextId;
        var note = NoteEvent.Start(id, pitch, velocity);
        if (Emit(id, note) && !_queue.Add(elapsed + GeneratorTime.AutoReleaseBeats(step), ScheduledQueue.Op.End, id, note))
            ReleaseOwner(id);
    }

    protected override void ClearState()
    {
        _queue.Clear();
        _phase = 0;
        _lastGrid = double.NaN;
        _started = false;
    }
}

/// <summary>
/// Runs <paramref name="voices"/> independent phase accumulators in lockstep on the host grid. Each voice resolves its own period,
/// pitch and optional active gate without overloading <see cref="NoteEvent.Channel"/>.
/// </summary>
internal sealed class MultiPulseStage(
    int voices,
    Func<int, double> stepBeats,
    Func<int, int> pitch,
    Func<int, bool>? active,
    float velocity) : NoteStage
{
    private readonly ScheduledQueue _queue = new();
    private readonly double[] _phases = new double[voices];
    private double _lastGrid = double.NaN;
    private bool _started;
    private long _nextId = (1L << 61) + (1L << 60);

    protected override void Compute(in BlockTime time)
    {
        while (_queue.TryTake(time.ElapsedEnd, out var item))
            ReleaseOwner(item.Owner);

        if (!time.GridRunning)
            return;

        if (!_started || time.Grid < _lastGrid - GeneratorTime.PhaseEpsilon || time.Grid - _lastGrid > 0.5)
        {
            Array.Clear(_phases);
            _started = true;
            _lastGrid = time.Grid;
            for (int i = 0; i < voices; i++)
            {
                double firstStep = GeneratorTime.ClampStepBeats(stepBeats(i));
                TryTrigger(time.Elapsed, i, firstStep);
            }
        }

        double delta = Math.Max(0.0, time.GridEnd - _lastGrid);
        _lastGrid = time.GridEnd;
        if (delta <= 0)
            return;

        for (int i = 0; i < voices; i++)
        {
            double step = GeneratorTime.ClampStepBeats(stepBeats(i));
            _phases[i] += delta / step;
            while (_phases[i] + GeneratorTime.PhaseEpsilon >= 1.0)
            {
                _phases[i] -= 1.0;
                TryTrigger(time.Elapsed, i, step);
            }
        }
    }

    private void TryTrigger(double elapsed, int voiceIndex, double step)
    {
        if (active is not null && !active(voiceIndex))
            return;

        int p = pitch(voiceIndex);
        if (p is < 0 or > 127)
            return;

        long id = ++_nextId;
        var note = NoteEvent.Start(id, p, velocity);
        if (Emit(id, note) && !_queue.Add(elapsed + GeneratorTime.AutoReleaseBeats(step), ScheduledQueue.Op.End, id, note))
            ReleaseOwner(id);
    }

    protected override void ClearState()
    {
        _queue.Clear();
        Array.Clear(_phases);
        _lastGrid = double.NaN;
        _started = false;
    }
}

/// <summary>Emits a Euclidean rhythm (Bjorklund distribution) stepped at <paramref name="stepBeats"/> on the host grid.</summary>
internal sealed class EuclideanStage(
    Func<int> pulses,
    Func<int> steps,
    Func<double> stepBeats,
    Func<int>? rotation,
    Func<int, int> pitch,
    float velocity) : NoteStage
{
    private readonly ScheduledQueue _queue = new();
    private double _phase;
    private double _lastGrid = double.NaN;
    private int _stepIndex;
    private bool _started;
    private long _nextId = (1L << 61) + (1L << 59);

    protected override void Compute(in BlockTime time)
    {
        while (_queue.TryTake(time.ElapsedEnd, out var item))
            ReleaseOwner(item.Owner);

        if (!time.GridRunning)
            return;

        double step = GeneratorTime.ClampStepBeats(stepBeats());
        int totalSteps = Math.Clamp(steps(), 1, 64);
        int totalPulses = Math.Clamp(pulses(), 0, totalSteps);
        int rot = rotation?.Invoke() ?? 0;

        if (!_started || time.Grid < _lastGrid - GeneratorTime.PhaseEpsilon || time.Grid - _lastGrid > 0.5)
        {
            _phase = 0;
            _stepIndex = 0;
            _started = true;
            _lastGrid = time.Grid;
            EvaluateStep(time.Elapsed, totalPulses, totalSteps, rot, step);
        }

        double delta = Math.Max(0.0, time.GridEnd - _lastGrid);
        _lastGrid = time.GridEnd;
        if (delta <= 0)
            return;

        _phase += delta / step;
        while (_phase + GeneratorTime.PhaseEpsilon >= 1.0)
        {
            _phase -= 1.0;
            _stepIndex = (_stepIndex + 1) % totalSteps;
            EvaluateStep(time.Elapsed, totalPulses, totalSteps, rot, step);
        }
    }

    private void EvaluateStep(double elapsed, int totalPulses, int totalSteps, int rot, double step)
    {
        if (totalPulses <= 0)
            return;

        int s = ((_stepIndex + rot) % totalSteps + totalSteps) % totalSteps;
        if (((s * totalPulses) % totalSteps) < totalPulses)
        {
            int p = pitch(_stepIndex);
            if (p is < 0 or > 127)
                return;

            long id = ++_nextId;
            var note = NoteEvent.Start(id, p, velocity);
            if (Emit(id, note) && !_queue.Add(elapsed + GeneratorTime.AutoReleaseBeats(step), ScheduledQueue.Op.End, id, note))
                ReleaseOwner(id);
        }
    }

    protected override void ClearState()
    {
        _queue.Clear();
        _phase = 0;
        _stepIndex = 0;
        _lastGrid = double.NaN;
        _started = false;
    }
}
