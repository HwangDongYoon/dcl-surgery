using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // Sounds of the operating room: monitor beat and alarm, vessel sealer, cautery, suction, poured saline. Every sound is computed here; there are no recordings.
    // Pitch, length and repetition are design choices for teaching. They follow no alarm standard and no device, and nothing here is for clinical use.
    enum SoundKind { Beat, Caution, Danger, Seal, Coagulation, Air, Gurgle, Pour }

    static class SoundBank
    {
        internal const int Rate = 44100;
        internal static bool Loops(SoundKind kind) => kind >= SoundKind.Coagulation;

        internal static float[] Make(SoundKind kind)
        {
            switch (kind)
            {
                case SoundKind.Beat: { var s = new float[Samples(0.11)]; Note(s, 0, 0.09, 740, 0.5, 1, 0.15); return s; }
                case SoundKind.Caution: { var s = new float[Samples(1.3)]; for (int i = 0; i < 3; i++) Note(s, i * 0.42, 0.24, i == 2 ? 523 : 440, 0.35, 1, 0.5, 0.35, 0.2); return s; }
                case SoundKind.Danger:
                {
                    var s = new float[Samples(2.6)]; double[] at = { 0, 0.2, 0.4, 0.72, 0.92 };
                    for (int half = 0; half < 2; half++) for (int i = 0; i < at.Length; i++) Note(s, half * 1.35 + at[i], 0.13, i < 3 ? 698 : 880, 0.35, 1, 0.6, 0.45, 0.3); return s;
                }
                case SoundKind.Seal: { var s = new float[Samples(2.3)]; Note(s, 0, 1.5, 440, 0.4, 1, 0.3, 0.1); Note(s, 1.65, 0.17, 988, 0.4, 1, 0.2); Note(s, 1.99, 0.17, 988, 0.4, 1, 0.2); return s; }
                case SoundKind.Coagulation:
                {
                    var s = Noise(1, 11, 2500, 9000, 0.25); // crackle under a buzzing tone; whole periods in one second, so the loop has no seam
                    for (int i = 0; i < s.Length; i++) { double t = (double)i / Rate; for (int k = 1; k <= 5; k += 2) s[i] += (float)(0.28 / k * Math.Sin(2 * Math.PI * 330 * k * t)); } return s;
                }
                case SoundKind.Air: return Noise(2, 7, 350, 2600, 0.5);
                case SoundKind.Gurgle: return Bubbles(2, 5, 46, 170, 620, 0.055, 0.6);
                default: { var s = Bubbles(2, 3, 150, 500, 1700, 0.018, 0.4); var hiss = Noise(2, 4, 900, 5000, 0.12); for (int i = 0; i < s.Length; i++) s[i] += hiss[i]; return s; }
            }
        }

        static int Samples(double seconds) => (int)(seconds * Rate);
        // One tone with overtones, faded in and out so that it does not click. level: peak of the sum.
        static void Note(float[] into, double at, double length, double hz, double level, params double[] partials)
        {
            double sum = 0; foreach (var p in partials) sum += p; int start = Samples(at), n = Samples(length);
            for (int i = 0; i < n && start + i < into.Length; i++)
            {
                double t = (double)i / Rate, fade = Math.Min(1, Math.Min(t / 0.008, (length - t) / 0.035)), v = 0; fade = fade * fade * (3 - 2 * fade);
                for (int k = 0; k < partials.Length; k++) v += partials[k] * Math.Sin(2 * Math.PI * hz * (k + 1) * t); into[start + i] += (float)(level * fade * v / sum);
            }
        }
        // Noise between two frequencies as a loop: the run beyond the end is blended into the beginning.
        static float[] Noise(double seconds, int seed, double low, double high, double level)
        {
            int n = Samples(seconds), over = Samples(0.12); var raw = new double[n + over]; var random = new System.Random(seed); double a = 1 - Math.Exp(-2 * Math.PI * high / Rate), b = 1 - Math.Exp(-2 * Math.PI * low / Rate), x = 0, y = 0, slow = 0;
            for (int i = -4000; i < raw.Length; i++) { x += a * (random.NextDouble() * 2 - 1 - x); y += a * (x - y); slow += b * (y - slow); if (i >= 0) raw[i] = y - slow; }
            for (int i = 0; i < over; i++) { double w = (double)i / over; raw[i] = raw[i] * Math.Sqrt(w) + raw[n + i] * Math.Sqrt(1 - w); }
            return Level(raw, n, level);
        }
        // Short rising tones at random moments; one that runs over the end goes on at the beginning.
        static float[] Bubbles(double seconds, int seed, int count, double low, double high, double decay, double level)
        {
            int n = Samples(seconds), length = Samples(decay * 6); var sum = new double[n]; var random = new System.Random(seed);
            for (int b = 0; b < count; b++)
            {
                int at = random.Next(n); double hz = low * Math.Pow(high / low, random.NextDouble()), loud = 0.3 + 0.7 * random.NextDouble(), phase = 0;
                for (int i = 0; i < length; i++) { double t = (double)i / Rate; phase += 2 * Math.PI * hz * (1 + 0.6 * t / decay / 6) / Rate; sum[(at + i) % n] += loud * Math.Min(1, t / 0.003) * Math.Exp(-t / decay) * Math.Sin(phase); }
            }
            return Level(sum, n, level);
        }
        static float[] Level(double[] raw, int n, double level)
        {
            double peak = 1e-9; for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(raw[i])); var s = new float[n]; for (int i = 0; i < n; i++) s[i] = (float)(raw[i] * level / peak); return s;
        }

        // Every build runs this (BuildMac) and stops when a sound is empty, too loud or would click.
        internal static void Check()
        {
            void Expect(bool ok, string what) { if (!ok) throw new Exception("Sound check failed: " + what); }
            foreach (SoundKind kind in Enum.GetValues(typeof(SoundKind)))
            {
                var s = Make(kind); double power = 0, step = 0; float peak = 0;
                for (int i = 0; i < s.Length; i++) { Expect(float.IsFinite(s[i]), kind + " finite"); power += s[i] * s[i]; peak = Math.Max(peak, Math.Abs(s[i])); if (i > 0) step = Math.Max(step, Math.Abs(s[i] - s[i - 1])); }
                Expect(peak <= 0.9f && Math.Sqrt(power / s.Length) > 0.01, kind + " level, peak " + peak);
                if (Loops(kind)) Expect(Math.Abs(s[0] - s[s.Length - 1]) <= step * 1.05, kind + " seam of the loop"); else Expect(Math.Abs(s[0]) < 0.001f && Math.Abs(s[s.Length - 1]) < 0.001f, kind + " silent at both ends");
            }
            int Rings(VitalsLevel level, float seconds, AlarmClock clock, SoundKind kind) { int n = 0; for (float t = 0; t < seconds; t += 0.05f) if (clock.Step(level, 0.05f) == kind) n++; return n; }
            var alarm = new AlarmClock(); Expect(Rings(VitalsLevel.Stable, 60, alarm, SoundKind.Caution) == 0, "silent while stable");
            Expect(alarm.Step(VitalsLevel.Caution, 0.05f) == SoundKind.Caution, "caution sounds at once"); Expect(Rings(VitalsLevel.Caution, 41, alarm, SoundKind.Caution) == 2, "caution repeats");
            Expect(Rings(VitalsLevel.Danger, 20, alarm, SoundKind.Danger) == 3, "danger follows and repeats faster"); Expect(Rings(VitalsLevel.Caution, 5, alarm, SoundKind.Caution) == 0, "no new alarm when it gets better");
            var border = new AlarmClock(); int bursts = 0; for (int i = 0; i < 200; i++) if (border.Step(i % 2 == 0 ? VitalsLevel.Caution : VitalsLevel.Stable, 0.05f) != null) bursts++; Expect(bursts <= 3, "a value on the border does not ring without a pause, " + bursts);
            Debug.Log("DCL_SOUND_CHECK PASS kinds=" + Enum.GetValues(typeof(SoundKind)).Length + " finite,level,no-click,seamless-loops,alarm-rhythm");
        }
    }

    // When the alarm sounds: at once when the state gets worse, then again and again until it is stable. Never two bursts within MinimumPause.
    sealed class AlarmClock
    {
        const float MinimumPause = 4, CautionEvery = 20, DangerEvery = 8; // s, design choices
        VitalsLevel rung; float since = 1000;
        internal SoundKind? Step(VitalsLevel level, float seconds)
        {
            since += seconds; if (level == VitalsLevel.Stable) { if (since > MinimumPause) rung = level; return null; }
            if (level < rung && since < CautionEvery) return null;
            if (since < (level > rung ? MinimumPause : level == VitalsLevel.Danger ? DangerEvery : CautionEvery)) return null;
            rung = level; since = 0; return level == VitalsLevel.Danger ? SoundKind.Danger : SoundKind.Caution;
        }
    }

    sealed class OperatingSound : MonoBehaviour
    {
        const string MutedKey = "sound.off"; static OperatingSound current;
        readonly Dictionary<SoundKind, AudioClip> clips = new Dictionary<SoundKind, AudioClip>(); readonly Dictionary<SoundKind, AudioSource> loops = new Dictionary<SoundKind, AudioSource>();
        readonly AlarmClock alarm = new AlarmClock(); AudioSource once; float sealLeft; int tour = -1; float tourTime; string recordTo; Recorder recorder; GameObject speakers;

        internal static bool Muted { get => PlayerPrefs.GetInt(MutedKey, 0) != 0; set { PlayerPrefs.SetInt(MutedKey, value ? 1 : 0); if (value && current != null) current.once.Stop(); } }

        // Tests and picture runs stay silent; -surgerySound lets a development run sound, -surgerySoundTour <file.wav> plays every sound once and records what is heard.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "-surgerySoundTour"); bool wanted = at >= 0 || Array.IndexOf(args, "-surgerySound") >= 0;
            if (!wanted && (Application.isBatchMode || Array.Exists(args, a => a.StartsWith("-surgery", StringComparison.Ordinal)))) return;
            var host = new GameObject("Operating room sound"); DontDestroyOnLoad(host); host.AddComponent<AudioListener>(); current = host.AddComponent<OperatingSound>();
            if (at >= 0 && at + 1 < args.Length) { current.recordTo = args[at + 1]; current.recorder = host.AddComponent<Recorder>(); current.tour = 0; }
        }

        // Loudness beside each other, after the levels of the clips: design choices.
        static float Volume(SoundKind kind) => kind switch { SoundKind.Beat => 0.6f, SoundKind.Seal => 0.9f, SoundKind.Coagulation => 0.6f, SoundKind.Air => 0.7f, SoundKind.Pour => 0.9f, _ => 1 };

        void Awake()
        {
            speakers = new GameObject("Speakers"); speakers.transform.SetParent(transform); // not on the listener: a filter there would then hear one source only
            foreach (SoundKind kind in Enum.GetValues(typeof(SoundKind)))
            {
                var data = SoundBank.Make(kind); var clip = AudioClip.Create(kind.ToString(), data.Length, 1, SoundBank.Rate, false); clip.SetData(data, 0); clips[kind] = clip;
                if (!SoundBank.Loops(kind)) continue; var source = Source(); source.clip = clip; source.loop = true; source.volume = 0; loops[kind] = source;
            }
            once = Source();
        }
        AudioSource Source() { var s = speakers.AddComponent<AudioSource>(); s.playOnAwake = false; s.spatialBlend = 0; return s; }
        void OnDestroy() { foreach (var clip in clips.Values) Destroy(clip); if (current == this) current = null; }

        /// <summary>The drawn ECG line reaches the top of a beat.</summary>
        internal static void Beat() { if (current != null && current.tour < 0 && current.Heard) current.once.PlayOneShot(current.clips[SoundKind.Beat], Volume(SoundKind.Beat)); }

        bool Heard { get { var s = SurgerySession.Instance; return s != null && !s.IsHome && !s.IsComplete && Application.isFocused && !Muted; } }

        void Update()
        {
            if (tour >= 0) { Tour(); return; }
            var s = SurgerySession.Instance; bool heard = Heard; float step = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            // The clock runs on while muted, so switching the sound on again does not ring at once.
            if (s != null && !s.IsHome && !s.IsComplete && Application.isFocused) { var ring = alarm.Step(s.Vitals.Now.level, step); if (ring != null && heard) Once(ring.Value); }
            var world = s != null ? s.SoundWorld : null; float left = world != null ? world.SealSecondsLeft : 0; if (left > sealLeft + 0.01f && heard) Once(SoundKind.Seal); sealLeft = left;
            int act = world != null ? world.LavageAct : 0; bool wet = world != null && world.LavageFill > 0;
            Loop(SoundKind.Coagulation, heard && s.Coagulating, step); Loop(SoundKind.Air, heard && act < 0, step); Loop(SoundKind.Gurgle, heard && act < 0 && wet, step); Loop(SoundKind.Pour, heard && act > 0, step);
        }
        void Once(SoundKind kind) { once.PlayOneShot(clips[kind], Volume(kind)); Debug.Log("DCL_SOUND " + kind); }
        void Loop(SoundKind kind, bool on, float step)
        {
            var source = loops[kind]; float volume = on ? Volume(kind) : 0; if (on && !source.isPlaying) { source.Play(); Debug.Log("DCL_SOUND " + kind); }
            source.volume = Mathf.MoveTowards(source.volume, volume, step * 6); if (volume <= 0 && source.volume <= 0 && source.isPlaying) source.Stop();
        }

        // Stable, sealer, cautery, pouring, suction, then falling pressure with a faster heart. Seconds and heart rates of the tour only.
        static readonly (float at, SoundKind kind, float until)[] Steps = { (4, SoundKind.Seal, 0), (8, SoundKind.Coagulation, 10.5f), (12, SoundKind.Pour, 15), (16, SoundKind.Air, 20.5f), (16, SoundKind.Gurgle, 19), (22, SoundKind.Caution, 0), (28, SoundKind.Danger, 0), (36, SoundKind.Danger, 0) };
        float tourBeat;
        void Tour()
        {
            float step = Mathf.Min(Time.unscaledDeltaTime, 0.1f), was = tourTime; tourTime += step; float rate = tourTime < 21 ? 98 : Mathf.Lerp(98, 130, (tourTime - 21) / 12);
            tourBeat += step * rate / 60; if (tourBeat >= 1) { tourBeat -= 1; once.PlayOneShot(clips[SoundKind.Beat], Volume(SoundKind.Beat)); }
            foreach (var s in Steps) if (s.until <= 0) { if (was < s.at && tourTime >= s.at) Once(s.kind); }
                else Loop(s.kind, tourTime >= s.at && tourTime < s.until, step);
            if (tourTime < 40) return; tour = -1; float[] heard = recorder.Stop(); WriteWave(recordTo, heard, recorder.Channels, AudioSettings.outputSampleRate); Debug.Log("DCL_SOUND_TOUR " + recordTo + " samples=" + heard.Length); Application.Quit();
        }
        // On the listener, so that it takes the whole mix. Only for the tour: a filter costs time in every audio block.
        sealed class Recorder : MonoBehaviour
        {
            List<float> kept = new List<float>(); readonly object gate = new object(); internal int Channels { get; private set; }
            void OnAudioFilterRead(float[] data, int channels) { lock (gate) { if (kept == null) return; Channels = channels; kept.AddRange(data); } }
            internal float[] Stop() { lock (gate) { var all = kept.ToArray(); kept = null; return all; } }
        }
        static void WriteWave(string path, float[] data, int channels, int rate)
        {
            using var w = new BinaryWriter(File.Create(path)); void Tag(string t) { foreach (char c in t) w.Write((byte)c); }
            Tag("RIFF"); w.Write(36 + data.Length * 2); Tag("WAVEfmt "); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16); Tag("data"); w.Write(data.Length * 2);
            foreach (float v in data) w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1, 1) * 32767));
        }
    }

    public sealed partial class SurgerySession { internal bool Coagulating => hemostasisGesture && SelectedTool == Cautery; internal SurgeryWorld SoundWorld => world; }
    public sealed partial class SurgeryWorld { internal int LavageAct => lavageAct; internal float SealSecondsLeft => sealCloseLeft; }
}
