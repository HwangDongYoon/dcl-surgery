using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // One recorded learner input. Pointer events carry the camera orbit and focus so screen positions replay onto the same view.
    [Serializable] public struct InputTraceEvent
    {
        public float time;
        public string kind; // screen, pointer, tool, begin, advance, back, view
        public Vector2 position;
        public bool held, down, up;
        public int value;
        public string text;
        public Vector3 camera; // yaw, elevation, distance
        public Vector3 focus; // camera focus (world m); zero in traces recorded before it was stored
    }

    // Append-only JSON-lines trace for real-mouse sessions; replay feeds the same events back for regression and frame timing.
    public sealed class InputTrace : IDisposable
    {
        readonly StreamWriter writer;
        readonly float start;
        public InputTrace(string path){writer=new StreamWriter(path,false){AutoFlush=true};start=Time.realtimeSinceStartup;}
        public void Write(InputTraceEvent e){e.time=Time.realtimeSinceStartup-start;writer.WriteLine(JsonUtility.ToJson(e));}
        public void Dispose()=>writer.Dispose();
        public static List<InputTraceEvent> Load(string path)
        {
            var events=new List<InputTraceEvent>();float previous=0;
            foreach(var line in File.ReadAllLines(path))
            {
                if(string.IsNullOrWhiteSpace(line))continue;var e=JsonUtility.FromJson<InputTraceEvent>(line);
                if(string.IsNullOrEmpty(e.kind)||!float.IsFinite(e.time)||e.time<previous||!float.IsFinite(e.position.x)||!float.IsFinite(e.position.y))throw new InvalidDataException("Invalid input trace line "+(events.Count+1));
                previous=e.time;events.Add(e);
            }
            return events;
        }
    }

    // Frame-time summary for replays; values are wall-clock per rendered frame, not GPU or physics timings.
    public sealed class FrameTimes
    {
        readonly List<float> samples=new List<float>();
        public void Add(float seconds){if(float.IsFinite(seconds)&&seconds>0)samples.Add(seconds);}
        public string Summary()
        {
            if(samples.Count==0)return "frames=0";var sorted=new List<float>(samples);sorted.Sort();
            float P(float q)=>sorted[Mathf.Clamp(Mathf.CeilToInt(q*sorted.Count)-1,0,sorted.Count-1)]*1000;
            return "frames="+sorted.Count+" p50Ms="+P(0.5f).ToString("F2")+" p95Ms="+P(0.95f).ToString("F2")+" maxMs="+(sorted[sorted.Count-1]*1000).ToString("F2");
        }
    }
}
