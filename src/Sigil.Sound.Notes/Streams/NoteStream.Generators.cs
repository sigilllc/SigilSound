namespace Sigil.Sound;

public sealed partial class NoteStream
{
    /// <summary>
    /// Emits a steady pulse locked to the host transport: one note every <paramref name="stepBeats"/> beats, starting on the first tick.
    /// </summary>
    /// <param name="stepBeats">Beats between triggers, above 0 up to 16 (e.g. 0.25 for sixteenth notes).</param>
    public static NoteStream Pulse(double stepBeats) => Pulse(stepBeats, pitch: 60, velocity: 0.8f);

    /// <summary>
    /// Emits a steady pulse locked to the host transport: one note every <paramref name="stepBeats"/> beats, starting on the first tick.
    /// </summary>
    /// <param name="stepBeats">Beats between triggers, above 0 up to 16 (e.g. 0.25 for sixteenth notes).</param>
    /// <param name="pitch">MIDI pitch, 0 to 127.</param>
    /// <param name="velocity">Note velocity, 0 to 1.</param>
    public static NoteStream Pulse(double stepBeats, int pitch, float velocity)
    {
        CheckBeats(stepBeats, nameof(stepBeats), allowZero: false, max: 16);
        CheckGeneratorNote(pitch, velocity);
        return new("Pulse", _ => new PulseStage(() => stepBeats, pitch, velocity));
    }

    /// <summary>
    /// Emits a steady pulse whose step size is read on every block from <paramref name="stepBeats"/>, locked to the host transport.
    /// Values are clamped to 0.03125..16 beats; non-finite values fall back to 0.25.
    /// </summary>
    /// <param name="stepBeats">Returns the current step size in beats.</param>
    public static NoteStream Pulse(Func<double> stepBeats)
    {
        ArgumentNullException.ThrowIfNull(stepBeats);
        return new("Pulse", _ => new PulseStage(stepBeats, pitch: 60, velocity: 0.8f));
    }

    /// <summary>
    /// Runs <paramref name="voices"/> independent phase voices (indexed <c>0..voices-1</c>) locked to the host transport.
    /// Each voice computes its own period via <paramref name="stepBeats"/> and its MIDI pitch via <paramref name="pitch"/> (pitches outside 0..127 are skipped).
    /// </summary>
    /// <param name="voices">Number of voices, 1 to 32.</param>
    /// <param name="stepBeats">Returns voice <c>i</c>'s period in beats (clamped to 0.03125..16).</param>
    /// <param name="pitch">Returns voice <c>i</c>'s MIDI pitch when it fires.</param>
    public static NoteStream Pulse(int voices, Func<int, double> stepBeats, Func<int, int> pitch)
    {
        if (voices is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(voices), voices, "Voices must be 1 to 32.");
        ArgumentNullException.ThrowIfNull(stepBeats);
        ArgumentNullException.ThrowIfNull(pitch);
        return new("Pulse", _ => new MultiPulseStage(voices, stepBeats, pitch, active: null, velocity: 0.8f));
    }

    /// <summary>
    /// Runs <paramref name="voices"/> independent phase voices (indexed <c>0..voices-1</c>) locked to the host transport.
    /// All phases advance in lockstep even when <paramref name="active"/> returns false, so voices enter and leave in phase.
    /// </summary>
    /// <param name="voices">Number of voices, 1 to 32.</param>
    /// <param name="stepBeats">Returns voice <c>i</c>'s period in beats (clamped to 0.03125..16).</param>
    /// <param name="pitch">Returns voice <c>i</c>'s MIDI pitch when it fires.</param>
    /// <param name="active">Returns true if voice <c>i</c> should emit when it triggers.</param>
    public static NoteStream Pulse(int voices, Func<int, double> stepBeats, Func<int, int> pitch, Func<int, bool> active)
    {
        if (voices is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(voices), voices, "Voices must be 1 to 32.");
        ArgumentNullException.ThrowIfNull(stepBeats);
        ArgumentNullException.ThrowIfNull(pitch);
        ArgumentNullException.ThrowIfNull(active);
        return new("Pulse", _ => new MultiPulseStage(voices, stepBeats, pitch, active, velocity: 0.8f));
    }

    /// <summary>
    /// Emits a Euclidean rhythm (Bjorklund distribution) of <paramref name="pulses"/> triggers spread across <paramref name="steps"/>
    /// steps, advancing by <paramref name="stepBeats"/> per step on the host transport.
    /// </summary>
    /// <param name="pulses">Active hits per cycle, 0 to <paramref name="steps"/>.</param>
    /// <param name="steps">Total steps per cycle, 1 to 64.</param>
    /// <param name="stepBeats">Duration of one step in beats, above 0 up to 16.</param>
    /// <param name="rotation">Step offset rotating the pattern.</param>
    /// <param name="pitch">MIDI pitch, 0 to 127.</param>
    /// <param name="velocity">Note velocity, 0 to 1.</param>
    public static NoteStream Euclidean(int pulses, int steps, double stepBeats, int rotation = 0, int pitch = 60, float velocity = 0.8f)
    {
        if (steps is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(steps), steps, "Steps must be 1 to 64.");
        if (pulses < 0 || pulses > steps) throw new ArgumentOutOfRangeException(nameof(pulses), pulses, "Pulses must be between 0 and steps.");
        CheckBeats(stepBeats, nameof(stepBeats), allowZero: false, max: 16);
        CheckGeneratorNote(pitch, velocity);
        return new("Euclidean", _ => new EuclideanStage(() => pulses, () => steps, () => stepBeats, () => rotation, _ => pitch, velocity));
    }

    /// <summary>
    /// Emits a Euclidean rhythm whose pulses, step count and step size can vary live on every block.
    /// </summary>
    /// <param name="pulses">Returns the number of hits (clamped to 0..steps).</param>
    /// <param name="steps">Returns the total steps (clamped to 1..64).</param>
    /// <param name="stepBeats">Returns the duration of one step in beats (clamped to 0.03125..16).</param>
    public static NoteStream Euclidean(Func<int> pulses, Func<int> steps, Func<double> stepBeats)
    {
        ArgumentNullException.ThrowIfNull(pulses);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(stepBeats);
        return new("Euclidean", _ => new EuclideanStage(pulses, steps, stepBeats, rotation: null, _ => 60, velocity: 0.8f));
    }

    /// <summary>
    /// Emits a Euclidean rhythm whose pulses, step count, step size and rotation can vary live on every block.
    /// </summary>
    /// <param name="pulses">Returns the number of hits (clamped to 0..steps).</param>
    /// <param name="steps">Returns the total steps (clamped to 1..64).</param>
    /// <param name="stepBeats">Returns the duration of one step in beats (clamped to 0.03125..16).</param>
    /// <param name="rotation">Step offset rotating the pattern.</param>
    public static NoteStream Euclidean(Func<int> pulses, Func<int> steps, Func<double> stepBeats, Func<int> rotation)
    {
        ArgumentNullException.ThrowIfNull(pulses);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(stepBeats);
        ArgumentNullException.ThrowIfNull(rotation);
        return new("Euclidean", _ => new EuclideanStage(pulses, steps, stepBeats, rotation, _ => 60, velocity: 0.8f));
    }

    /// <summary>
    /// Emits a Euclidean rhythm whose pulses, step count, step size, rotation and per-step pitch can vary live on every block.
    /// </summary>
    /// <param name="pulses">Returns the number of hits (clamped to 0..steps).</param>
    /// <param name="steps">Returns the total steps (clamped to 1..64).</param>
    /// <param name="stepBeats">Returns the duration of one step in beats (clamped to 0.03125..16).</param>
    /// <param name="rotation">Optional step offset rotating the pattern (pass null for 0).</param>
    /// <param name="pitch">Returns the MIDI pitch for the active step index (pitches outside 0..127 are skipped).</param>
    public static NoteStream Euclidean(Func<int> pulses, Func<int> steps, Func<double> stepBeats, Func<int>? rotation, Func<int, int> pitch)
    {
        ArgumentNullException.ThrowIfNull(pulses);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(stepBeats);
        ArgumentNullException.ThrowIfNull(pitch);
        return new("Euclidean", _ => new EuclideanStage(pulses, steps, stepBeats, rotation, pitch, velocity: 0.8f));
    }

    private static void CheckGeneratorNote(int pitch, float velocity)
    {
        if (pitch is < 0 or > 127)
            throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be between 0 and 127.");
        if (!float.IsFinite(velocity) || velocity is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(velocity), velocity, "Velocity must be between 0 and 1.");
    }
}
