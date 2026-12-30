using UnityEngine;
using UnityEngine.UIElements;

namespace DCL.Surgery
{
    /// <summary>Patient monitor: a drawn ECG line, heart rate, blood pressure and one word for the state. Teaching values (PatientVitals), not for clinical use.
    /// The lines are drawings at the shown heart and breathing rate, not a simulated ECG and not a measured breath (no CO2: it has no sourced value). room: the still picture on the machine in the operating room.</summary>
    sealed class VitalsMonitor : VisualElement
    {
        const int Columns = 400; const float Seconds = 3.2f, AirSeconds = 12, Gap = 0.05f, Peak = 0.315f; // columns and seconds across the line, slower for the breath as on real monitors; share of it left blank before the pen
        readonly float[] trace = new float[Columns], air = new float[Columns]; readonly VisualElement line; readonly Label rate, pressure, mean, oxygen, breaths, state, note; readonly bool room;
        internal readonly Button Sound; // null on the machine in the room
        float pen, beat, airPen, breath; double last; VitalsReading shown; bool any;

        internal VitalsMonitor(bool room = false)
        {
            this.room = room; pickingMode = PickingMode.Ignore; AddToClassList("vitals"); if (room) { AddToClassList("vitals-room"); styleSheets.Add(Resources.Load<StyleSheet>("SurgeryUI")); }
            line = new VisualElement { pickingMode = PickingMode.Ignore }; line.AddToClassList("vitals-line"); line.generateVisualContent += Draw; Add(line);
            var numbers = new VisualElement { pickingMode = PickingMode.Ignore }; numbers.AddToClassList("vitals-numbers"); Add(numbers);
            var top = Row(numbers); Text("심박", "vitals-name", top); rate = Text("", "vitals-rate", top);
            var middle = Row(numbers); Text("혈압", "vitals-name", middle); pressure = Text("", "vitals-pressure", middle); mean = Text("", "vitals-mean", middle);
            var low = Row(numbers); Text("산소", "vitals-name", low); oxygen = Text("", "vitals-oxygen", low); Text("호흡", "vitals-name", low); breaths = Text("", "vitals-breaths", low);
            state = Text("", "vitals-state", this); if (!room) { note = Text("교육용 값", "vitals-note", this); Sound = new Button(() => { OperatingSound.Muted = !OperatingSound.Muted; NameSound(); }); Sound.AddToClassList("vitals-sound"); Add(Sound); NameSound(); }
            for (int i = 0; i < Columns; i++) trace[i] = Ecg((float)i / Columns * Seconds * 98 / 60 + 0.35f); // a full line from the start
            pen = room ? 0 : Columns * 0.6f; airPen = room ? 0 : Columns * 0.35f; schedule.Execute(Tick).Every(room ? 1000 : 33);
        }
        void NameSound() => Sound.text = OperatingSound.Muted ? "소리 끔" : "소리 켬";
        static VisualElement Row(VisualElement parent) { var r = new VisualElement { pickingMode = PickingMode.Ignore }; r.AddToClassList("vitals-row"); parent.Add(r); return r; }
        static Label Text(string value, string style, VisualElement parent) { var l = new Label(value) { pickingMode = PickingMode.Ignore }; l.AddToClassList(style); parent.Add(l); return l; }

        void Tick()
        {
            var vitals = AnaesthesiaStation.Current?.Vitals; if (vitals == null || panel == null) return; var now = vitals.Now; double time = Time.realtimeSinceStartupAsDouble; float passed = Mathf.Min(0.25f, (float)(time - last)); last = time;
            int hr = Mathf.RoundToInt(now.heartRate), was = Mathf.RoundToInt(shown.heartRate);
            if (!any || hr != was || Mathf.RoundToInt(now.mean) != Mathf.RoundToInt(shown.mean) || now.level != shown.level)
            {
                if (!any) { for (int i = 0; i < Columns; i++) air[i] = Breath((float)i / Columns * AirSeconds * vitals.Breaths / 60); breath = Mathf.Repeat(airPen / Columns * AirSeconds * vitals.Breaths / 60, 1); line.MarkDirtyRepaint(); }
                oxygen.text = Mathf.RoundToInt(vitals.Oxygen * 100) + "%"; breaths.text = Mathf.RoundToInt(vitals.Breaths).ToString();
                any = true; shown = now; rate.text = hr.ToString(); pressure.text = Mathf.RoundToInt(now.systolic) + "/" + Mathf.RoundToInt(now.diastolic); mean.text = "(" + Mathf.RoundToInt(now.mean) + ")";
                state.text = now.level == VitalsLevel.Danger ? "위험" : now.level == VitalsLevel.Caution ? "주의" : "안정"; state.EnableInClassList("caution", now.level == VitalsLevel.Caution); state.EnableInClassList("danger", now.level == VitalsLevel.Danger);
            }
            if (note != null) { string said = vitals.FluidRunning ? "마취 담당: 수액 " + Mathf.RoundToInt(vitals.FluidGivenMl / 10) * 10 + " mL · 교육용 값" : "교육용 값"; if (note.text != said) note.text = said; }
            if (room || resolvedStyle.display == DisplayStyle.None || worldBound.width <= 0) return;
            float to = pen + passed / Seconds * Columns; for (int i = Mathf.FloorToInt(pen) + 1; i <= Mathf.FloorToInt(to); i++) { float before = beat; beat = Mathf.Repeat(beat + Seconds / Columns * now.heartRate / 60, 1); if (before < Peak && beat >= Peak) OperatingSound.Beat(); trace[i % Columns] = Ecg(beat); }
            pen = Mathf.Repeat(to, Columns);
            to = airPen + passed / AirSeconds * Columns; for (int i = Mathf.FloorToInt(airPen) + 1; i <= Mathf.FloorToInt(to); i++) { breath = Mathf.Repeat(breath + AirSeconds / Columns * vitals.Breaths / 60, 1); air[i % Columns] = Breath(breath); }
            airPen = Mathf.Repeat(to, Columns); line.MarkDirtyRepaint();
        }
        // One beat over phase 0 to 1: P wave, QRS, T wave. A drawing.
        static float Ecg(float phase)
        {
            phase = Mathf.Repeat(phase, 1); float Wave(float at, float width, float height) => height * Mathf.Exp(-(phase - at) * (phase - at) / (2 * width * width));
            return Wave(0.18f, 0.028f, 0.13f) + Wave(0.285f, 0.010f, -0.14f) + Wave(Peak, 0.013f, 1f) + Wave(0.348f, 0.012f, -0.26f) + Wave(0.56f, 0.045f, 0.24f);
        }
        static float Breath(float phase) { float rise = 0.5f - 0.5f * Mathf.Cos(phase * 2 * Mathf.PI); return rise * rise; } // the shape of the belly's own movement (TickBreathing)
        void Draw(MeshGenerationContext context)
        {
            var p = context.painter2D; float w = line.contentRect.width, h = line.contentRect.height; if (!(w > 1) || !(h > 1)) return;
            p.lineWidth = room ? 3 : 1.8f; p.lineJoin = LineJoin.Round; Line(p, trace, pen, w, h * 0.60f, h * 0.54f, new Color(0.37f, 0.90f, 0.55f)); Line(p, air, airPen, w, h * 0.96f, h * 0.17f, new Color(0.95f, 0.89f, 0.48f));
        }
        void Line(Painter2D p, float[] values, float at, float w, float foot, float tall, Color colour)
        {
            p.strokeColor = colour; bool down = false; int head = Mathf.FloorToInt(at), blank = room ? 0 : Mathf.CeilToInt(Gap * Columns); p.BeginPath();
            for (int i = 0; i < Columns; i++)
            {
                if (Mathf.Repeat(i - head - 1, Columns) < blank) { down = false; continue; }
                var point = new Vector2(w * i / (Columns - 1), foot - tall * values[i]); if (down) p.LineTo(point); else p.MoveTo(point); down = true;
            }
            p.Stroke();
        }
    }
}
