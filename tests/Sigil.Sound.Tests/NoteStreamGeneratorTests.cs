namespace Sigil.Sound.Tests;

/// <summary>
/// Unit tests for <see cref="Chord.ToScale"/>, dynamic <see cref="NoteStream.Length(Func{NoteEvent, double})"/>, and the
/// generative rhythm streams (<see cref="NoteStream.Pulse"/>, <see cref="NoteStream.Euclidean"/>).
/// </summary>
public class NoteStreamGeneratorTests
{
    [Fact]
    public void Chord_ToScale_folds_extensions_into_one_octave_and_stacks_by_octave()
    {
        var maj9 = Chord.Parse("c4:maj9").ToScale();
        // C(0) D(2) E(4) G(7) B(11), then C(12) and B(-1)
        Assert.Equal([60, 62, 64, 67, 71, 72, 59], Enumerable.Range(-1, 7).Order().Select(i => i).Count() > 0
            ? new[] { 0, 1, 2, 3, 4, 5, -1 }.Select(d => maj9[d]).ToArray()
            : []);

        var m9 = Chord.Parse("c4:m9").ToScale();
        Assert.Equal([60, 62, 63, 67, 70, 72], new[] { 0, 1, 2, 3, 4, 5 }.Select(d => m9[d]).ToArray());
    }

    [Fact]
    public void Dynamic_Length_reads_duration_per_note_and_clamps_invalid_values()
    {
        using var rig = new NoteRig(bpm: 120);
        double gate = 0.25;
        rig.Run(NoteStream.Pulse(1.0).Length(_ => gate));

        rig.RenderBeats(0.9);
        var firstEnd = Assert.Single(rig.Ends);
        Assert.InRange(firstEnd.Beat, 0.24, 0.30);

        gate = 1.5;
        rig.Forget();
        rig.RenderBeats(1.8); // captures beat 1.0 start and beat 2.5 end
        var secondStart = rig.Starts.First();
        var secondEnd = rig.Ends.First(e => e.Event.Id == secondStart.Event.Id);
        Assert.InRange(secondEnd.Beat - secondStart.Beat, 1.45, 1.55);
    }

    [Fact]
    public void Dynamic_Length_falls_back_to_quarter_beat_when_non_finite()
    {
        using var rig = new NoteRig(bpm: 120);
        rig.Run(NoteStream.Pulse(1.0).Length(_ => double.NaN));

        rig.RenderBeats(0.5);
        var start = Assert.Single(rig.Starts);
        var end = Assert.Single(rig.Ends);
        Assert.InRange(end.Beat - start.Beat, 0.23, 0.28);
        rig.AssertAllEnded();
    }

    [Fact]
    public void Pulse_emits_on_beat_grid_and_follows_dynamic_step_size()
    {
        using var rig = new NoteRig(bpm: 120);
        double step = 0.5;
        rig.Run(NoteStream.Pulse(() => step).Select(n => n with { Pitch = 64, Velocity = 0.7f }));

        rig.RenderBeats(2.0);
        // Fires at 0.0, 0.5, 1.0, 1.5 (and possibly 2.0 at block edge)
        Assert.InRange(rig.Starts.Count(), 4, 5);
        Assert.All(rig.Starts, s => Assert.Equal((64, 0.7f), (s.Event.Pitch, s.Event.Velocity)));

        step = 0.25;
        rig.Forget();
        rig.RenderBeats(1.0);
        Assert.InRange(rig.Starts.Count(), 3, 5);

        rig.Clock.Running = false;
        rig.Forget();
        rig.RenderBeats(1.0);
        Assert.Empty(rig.Starts);
    }

    [Fact]
    public void Euclidean_produces_expected_bjorklund_hits_and_supports_rotation()
    {
        // (3, 8) with stepBeats = 0.5 covers 8 steps in 4.0 beats: X..X..X. -> hits at beats 0.0, 1.5, 3.0.
        using var rig = new NoteRig(bpm: 120);
        rig.Run(NoteStream.Euclidean(3, 8, 0.5));
        rig.RenderBeats(3.9);

        var beats = rig.Starts.Select(s => s.Beat).ToArray();
        Assert.Equal(3, beats.Length);
        Assert.InRange(beats[0], 0.0, 0.02);
        Assert.InRange(beats[1], 1.48, 1.53);
        Assert.InRange(beats[2], 2.98, 3.03);
        rig.AssertAllEnded();

        // Rotation by 1 shifts hits to steps 2, 5, 7 -> beats 1.0, 2.5, 3.5.
        using var rotated = new NoteRig(bpm: 120);
        rotated.Run(NoteStream.Euclidean(3, 8, 0.5, rotation: 1));
        rotated.RenderBeats(3.9);

        var rBeats = rotated.Starts.Select(s => s.Beat).ToArray();
        Assert.Equal(3, rBeats.Length);
        Assert.InRange(rBeats[0], 0.98, 1.03);
        Assert.InRange(rBeats[1], 2.48, 2.53);
        Assert.InRange(rBeats[2], 3.48, 3.53);
    }

    [Fact]
    public void Euclidean_supports_per_step_pitch_without_touching_Channel()
    {
        var scale = Scale.Parse("c4 major pentatonic");
        using var rig = new NoteRig(bpm: 120);
        // (3, 8) hits on steps 0, 3, 6 -> scale[0]=60, scale[3]=67, scale[6]=74
        rig.Run(NoteStream.Euclidean(() => 3, () => 8, () => 0.5, rotation: null, pitch: step => scale[step]));
        rig.RenderBeats(3.9);

        Assert.Equal([60, 67, 74], rig.Starts.Select(s => s.Event.Pitch).ToArray());
        Assert.All(rig.Starts, s => Assert.Equal(0, s.Event.Channel));
        rig.AssertAllEnded();
    }

    [Fact]
    public void MultiVoice_Pulse_starts_in_unison_drifts_apart_realigns_and_keeps_Channel_zero()
    {
        using var rig = new NoteRig(bpm: 120);
        double step = 0.5;
        double drift = 0.0625; // realigns every 16 steps = 8 beats
        int activeCount = 4;
        rig.Run(NoteStream.Pulse(
            voices: 4,
            stepBeats: i => step / (1.0 + i * drift),
            pitch: i => 60 + i,
            active: i => i < activeCount));

        // Just past beat 0: all 4 voices strike together in unison, all with Channel == 0.
        rig.RenderBeats(0.05);
        Assert.Equal([60, 61, 62, 63], rig.Starts.Select(s => s.Event.Pitch).Order().ToArray());
        Assert.All(rig.Starts, s => Assert.Equal(0, s.Event.Channel));

        // Render through beat 8.2 (past realignment at beat 8.0).
        rig.RenderBeats(8.2);
        var byVoice = Enumerable.Range(0, 4)
            .Select(v => rig.Starts.Where(s => s.Event.Pitch == 60 + v).Select(s => s.Beat).ToArray())
            .ToArray();

        // Voice 0 has triggers at 0 and 8; voice i has +i extra triggers over the 8-beat cycle and aligns at beat ~8.0.
        for (int v = 0; v < 4; v++)
        {
            Assert.Contains(byVoice[v], b => Math.Abs(b - 8.0) < 0.03);
        }

        // Voice 1 (17 triggers) vs Voice 0 (16 triggers) in [0, 8.2]: drift is visible mid-cycle.
        Assert.DoesNotContain(byVoice[1], b => b > 1.0 && b < 7.0 && byVoice[0].Any(b0 => Math.Abs(b0 - b) < 0.02));
        rig.AssertAllEnded();
    }
}
