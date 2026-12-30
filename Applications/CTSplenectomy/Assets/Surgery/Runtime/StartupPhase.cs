using System.Collections;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace DCL.Surgery
{
    // Startup timing (2026-12-12): one DCL_STARTUP_PHASE line per phase boundary, ms since the previous mark.
    // Start-up stage 3: during the synchronous scene Awake the collector runs only at a phase boundary with more than CollectAbove in use
    // (about 3 collections of ~25 ms instead of ~60 automatic ones, ~0.7 s on Mac; peak heap ~1.1 GB instead of ~0.9 GB); it is back to
    // automatic from AfterSceneLoad on, or when the loading screen (which steps the start-up over frames) ends. Players only; results do not
    // depend on when garbage is collected.
    static class StartupPhase
    {
        static readonly Stopwatch clock=Stopwatch.StartNew();static bool done;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void BeforeScene(){if(!Application.isEditor)GarbageCollector.GCMode=GarbageCollector.Mode.Manual;Mark("engine");}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void AfterScene(){if(!LoadingScreen.Active)GarbageCollector.GCMode=GarbageCollector.Mode.Enabled;}
        const long CollectAbove=768L<<20;  // managed bytes in use
        // Silent after the first frame (or frame 1 when end-of-frame never comes, -nographics), so marks inside per-frame code (RenderState) cost one branch.
        // The loading screen's frames do not count (LoadingScreen.Frames).
        internal static void Mark(string name)
        {
            LoadingScreen.Note(name);
            if(done||!LoadingScreen.Active&&Time.frameCount>1+LoadingScreen.Frames)return;
            if(GarbageCollector.GCMode==GarbageCollector.Mode.Manual&&Profiler.GetMonoUsedSizeLong()>CollectAbove)System.GC.Collect();
            UnityEngine.Debug.LogFormat(LogType.Log,LogOption.NoStacktrace,null,"DCL_STARTUP_PHASE name={0} ms={1} t={2}",name,clock.ElapsedMilliseconds,Time.realtimeSinceStartupAsDouble.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            clock.Restart();
        }
        internal static IEnumerator FirstFrame(){do yield return new WaitForEndOfFrame();while(LoadingScreen.Active||Time.frameCount<=LoadingScreen.Frames);Mark("first_frame");done=true;LoadingScreen.WindowPresented=true;}
    }
}
