using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.UIElements;
using Loop = UnityEngine.PlayerLoop;

namespace DCL.Surgery
{
    // Startup loading screen (user decision 2026-12-13 "로딩 화면 추가"): user runs only. -batchmode, the editor and every other -surgery* flag
    // (self-tests, captures, previews, probes) keep the synchronous Awake. The startup steps run in the same order with the same inputs; between
    // StartupPhase marks whole frames are presented while script callbacks (Start/Update/LateUpdate/FixedUpdate, coroutines) and the scene cameras
    // are suspended, so only this overlay changes on screen. Game time stays at zero until the first frame, which then runs the whole default loop,
    // so the scene renders as after the synchronous start. Forced in batch, captures match the synchronous ones byte for byte except where
    // frame-time smoothing is still settling: the synchronous first frame's unscaled step is the whole start-up and snaps it, here it is one frame.
    // -surgeryLoadingScreen forces it on (timing, that check); -surgeryLoadingShot <png> also writes
    // the overlay at about half progress from an offscreen panel (review image, works headless).
    sealed class LoadingScreen : MonoBehaviour
    {
        // Phase weights: Windows golden ms per StartupPhase mark (Windows log after #217; pv_settle, pt_pose and skin_closure re-measured on #228 head,
        // veil_maps, bowel_omentum_maps and up_shade scaled by their Mac #228 drop), so the bar moves evenly on the slowest machine.
        // The label shows the group of the next phase, the work under way. A mark not listed only keeps the bar where it is.
        static readonly (string label,string phases)[] Steps={
            ("수술실 준비","awake:4 ct_viewer:22 profile:24 camera_lights:1 skin_shader:2 ligament_maps:9 materials:0 interaction:1 masks:0 existing_load:145 proxy_skin_continue:75 existing_build_projection:309 lamp:0 fallback:0 body:0"),
            ("장기 준비","ct_read_liver:60 ct_finish_liver:627 ct_liver:0 ct_read_stomach:19 ct_finish_stomach:332 ct_stomach:0 ct_read_bowel:18 ct_finish_bowel:239 ct_bowel:0 ct_read_bone:45 ct_bone:0 ct_read_artery:0 ct_finish_artery:28 ct_artery:0 ct_read_vein:1 ct_finish_vein:33 ct_vein:0 ct_read_kidneys:11 ct_finish_kidneys:148 ct_kidneys:0 ct_read_candidate50:7 ct_finish_candidate50:112 ct_candidate50:0 derived_organs:0 spleen_capsule:6 spleen_motion:4 bowel_loops:47 bed_organs:584 capsule_material:225 vessels:3 shapes:0"),
            ("환축 모델 준비","pharaoh_patient:0 pt_instantiate:241 pt_bind_skin:9 pt_pose:1173 pt_recess:159 pt_round_trunk:96 pt_projection:442 golden_patient:0 source_options:0 instrument_set:0"),
            ("수술포 배치","layer_material:0 drape_shader:0 tissues:0 pv_setup:15 pv_cloth_heightfield:362 pv_patches:442 pv_settle:1211 pv_unfold:445 pv_cloth_pointer:86 pv_walls_beds_peritoneum:2 pv_omenta:3 pv_cavity:53 procedure_visuals:0 drape_projection:447"),
            ("복막·대망 준비","veil_maps:14 veil_edge:14 veil_shade:162 veil_lace:197 peritoneum:76 bowel_omentum_maps:22 bowel_omentum_edge:227 bowel_omentum_shade:127 bowel_omentum_drape:63 lower_cavity:113 exploration_motion:1"),
            ("수술 기구 준비","support_pad:587 pad_weave:12 gauze:1 support_position:16 specimen:12 operative_hand:72"),
            ("피부 봉합 준비","skin_source:2 skin_closure:692 skin_gape:0 towel_clamps:5 limb_ties:54 fascia_subcutis_closure:0 closure_mask:0 moved_wound_mask:0"),
            ("화면 준비","update_masks:0 apply_surface_finishing:0 prepare_liver_distance:2 ss_begin:10 ss_view:2 ss_masks:0 up_vessels:810 up_cover:64 up_omentum_mesh:202 up_shade:129 up_omentum:0 set_stage:30 visibility_audit:0 world_initialized:0 ui:242 awake_tests:9 preview_stage:1 first_frame:1629"),
        };
        const double SliceMs=150;   // startup work between two presented frames
        const float FadeSeconds=0.35f;

        internal static bool Active{get;private set;}
        internal static int Frames;  // frames the loading screen consumed (StartupPhase keeps marking through them)
        static LoadingScreen instance;
        static IEnumerator steps;static Action after;static PlayerLoopSystem saved;
        static readonly List<Camera> hidden=new List<Camera>();
        static readonly Dictionary<string,(int order,float weight)> phases=new Dictionary<string,(int,float)>();
        static readonly List<string> labels=new List<string>();
        static readonly HashSet<string> seen=new HashSet<string>();
        static float total,done,timeScale;static int current=-1;
        static string shotPath;static bool shotPending,shotTaken,presented,finishing;

        Camera backdrop;PanelSettings settings;Font font;RenderTexture shotTarget;
        VisualElement root,fill;Label step,percent;
        static readonly Color Backdrop=new Color(.07f,.075f,.085f);

        // Dark window before the first frame (Windows user-path grabs, 2026-12-14): with the Unity splash off (#234) the Windows player
        // window shows its unpainted client area, white, from its creation (~1.1 s after launch) until the first presented frame (~1.7 s)
        // while the main thread is still loading. No player setting colours that window, so from the earliest script hook a background
        // thread sets its class background brush and fills its client area with the backdrop colour every 15 ms (a few user32 calls,
        // nothing on the main thread) until the loading screen's first frame is presented (or the first frame without it; 20 s at most).
        // Windows players with a window only; Mac and batchmode do not run it.
        internal static volatile bool WindowPresented;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void DarkWindow()
        {
            if(Application.platform!=RuntimePlatform.WindowsPlayer||Application.isBatchMode)return;
            Color32 c=Backdrop;uint colour=(uint)(c.r|c.g<<8|c.b<<16),pid=(uint)Process.GetCurrentProcess().Id;
            new System.Threading.Thread(()=>
            {
                IntPtr brush=CreateSolidBrush(colour);var clock=Stopwatch.StartNew();long first=-1;int fills=0;
                while(!WindowPresented&&clock.ElapsedMilliseconds<20000)
                {
                    for(IntPtr w=FindWindowExW(IntPtr.Zero,IntPtr.Zero,"UnityWndClass",null);w!=IntPtr.Zero;w=FindWindowExW(IntPtr.Zero,w,"UnityWndClass",null))
                    {
                        GetWindowThreadProcessId(w,out uint owner);if(owner!=pid)continue;
                        SetClassLongPtrW(w,-10,brush);  // GCLP_HBRBACKGROUND
                        IntPtr dc=GetDC(w);if(dc==IntPtr.Zero)continue;
                        GetClientRect(w,out RECT r);FillRect(dc,ref r,brush);ReleaseDC(w,dc);fills++;if(first<0)first=clock.ElapsedMilliseconds;
                    }
                    System.Threading.Thread.Sleep(15);
                }
                UnityEngine.Debug.LogFormat(LogType.Log,LogOption.NoStacktrace,null,"DCL_DARK_WINDOW first_fill_ms={0} fills={1} stop_ms={2}",first,fills,clock.ElapsedMilliseconds);
            }){IsBackground=true,Name="DCL dark window"}.Start();
        }
        [StructLayout(LayoutKind.Sequential)] struct RECT{public int left,top,right,bottom;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent,IntPtr after,string className,string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [DllImport("user32.dll")] static extern IntPtr SetClassLongPtrW(IntPtr window,int index,IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out RECT rect);
        [DllImport("user32.dll")] static extern int FillRect(IntPtr dc,ref RECT rect,IntPtr brush);
        [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(uint color);

        internal static bool Wanted(string[] args)
        {
            if(Array.IndexOf(args,"-surgeryLoadingScreen")>=0||Array.IndexOf(args,"-surgeryLoadingShot")>=0)return true;
            if(Application.isBatchMode||Application.isEditor)return false;
            foreach(var arg in args)if(arg.StartsWith("-surgery",StringComparison.Ordinal)&&arg!="-surgeryPatientPharaoh")return false;
            return true;
        }

        // Called from Awake in place of the synchronous run: startup steps first, then the rest of Awake, then one "화면 준비" frame, then the first frame.
        internal static void Run(IEnumerator startup,Action rest)
        {
            var args=Environment.GetCommandLineArgs();int shot=Array.IndexOf(args,"-surgeryLoadingShot");
            shotPath=shot>=0&&shot+1<args.Length?Path.GetFullPath(args[shot+1]):null;shotPending=shotTaken=presented=finishing=false;
            phases.Clear();labels.Clear();seen.Clear();total=done=0;current=-1;
            foreach(var (label,list) in Steps)foreach(var entry in list.Split(' '))
            {
                int colon=entry.IndexOf(':');float weight=float.Parse(entry.Substring(colon+1),System.Globalization.CultureInfo.InvariantCulture);
                phases.Add(entry.Substring(0,colon),(labels.Count,weight));labels.Add(label);total+=weight;
            }
            steps=startup;after=rest;Active=true;
            try{steps.MoveNext();}catch{Active=false;throw;}  // render settings before the first drawn frame (SurgeryWorld.InitializeSteps)
            timeScale=Time.timeScale;Time.timeScale=0;  // game time starts with the first frame, as in the synchronous start
            instance=new GameObject("Loading screen").AddComponent<LoadingScreen>();instance.Build();
            saved=PlayerLoop.GetCurrentPlayerLoop();PlayerLoop.SetPlayerLoop(Suspended(saved));
        }

        internal static void Note(string phase)
        {
            if(!Active||!phases.TryGetValue(phase,out var entry))return;
            current=entry.order;if(seen.Add(phase))done+=entry.weight;
        }

        // The default loop minus every script callback and fixed step, plus Tick at the start of Update and EndOfFrame after rendering;
        // engine input, UI and rendering stay.
        static PlayerLoopSystem Suspended(PlayerLoopSystem loop)
        {
            var top=(PlayerLoopSystem[])loop.subSystemList.Clone();
            for(int i=0;i<top.Length;i++)
            {
                if(top[i].subSystemList==null)continue;
                var kept=new List<PlayerLoopSystem>();
                if(top[i].type!=typeof(Loop.FixedUpdate))foreach(var system in top[i].subSystemList)
                    if(system.type!=typeof(Loop.EarlyUpdate.ScriptRunDelayedStartupFrame)&&system.type!=typeof(Loop.Update.ScriptRunBehaviourUpdate)&&system.type!=typeof(Loop.Update.ScriptRunDelayedDynamicFrameRate)&&system.type!=typeof(Loop.Update.ScriptRunDelayedTasks)&&system.type!=typeof(Loop.PreLateUpdate.ScriptRunBehaviourLateUpdate))kept.Add(system);
                if(top[i].type==typeof(Loop.Update))kept.Insert(0,new PlayerLoopSystem{type=typeof(LoadingScreen),updateDelegate=Tick});
                if(top[i].type==typeof(Loop.PostLateUpdate))kept.Add(new PlayerLoopSystem{type=typeof(LoadingScreen),updateDelegate=EndOfFrame});
                top[i].subSystemList=kept.ToArray();
            }
            loop.subSystemList=top;return loop;
        }
        // The default loop plus, at the start of EarlyUpdate (after this frame's time was taken), one call that restores the time scale and the default loop.
        static PlayerLoopSystem Resuming(PlayerLoopSystem loop)
        {
            var top=(PlayerLoopSystem[])loop.subSystemList.Clone();
            for(int i=0;i<top.Length;i++)if(top[i].type==typeof(Loop.EarlyUpdate))
            {
                var kept=new List<PlayerLoopSystem>(top[i].subSystemList);
                kept.Insert(0,new PlayerLoopSystem{type=typeof(LoadingScreen),updateDelegate=()=>{Time.timeScale=timeScale;PlayerLoop.SetPlayerLoop(saved);}});
                top[i].subSystemList=kept.ToArray();
            }
            loop.subSystemList=top;return loop;
        }

        static void Tick()
        {
            instance.backdrop.enabled=false;foreach(var camera in hidden)if(camera)camera.enabled=true;hidden.Clear();
            if(shotPending)instance.WriteShot();
            long start=Stopwatch.GetTimestamp();
            try
            {
                if(presented)ShaderWarmup.Step(false);
                if(presented)  // the first Tick only presents the empty overlay
                    do
                    {
                        if(steps!=null){if(steps.MoveNext())continue;steps=null;}
                        var rest=after;after=null;rest();current=phases["first_frame"].order;done=total;finishing=true;ShaderWarmup.Step(true);break;
                    }
                    while((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency<SliceMs);
                presented=true;
            }
            catch(Exception error){steps=null;after=null;finishing=true;UnityEngine.Debug.LogException(error);}
            instance.Show();
            foreach(var camera in Camera.allCameras){camera.enabled=false;hidden.Add(camera);}
            instance.backdrop.enabled=true;
        }

        // After the "화면 준비" frame is drawn: the next frame is the first frame and runs the whole default loop (Start, Update, LateUpdate)
        // at game time zero, as the synchronous start's first frame does.
        static void EndOfFrame()
        {
            if(!WindowPresented){WindowPresented=true;UnityEngine.Debug.Log("DCL_LOADING_FIRST_FRAME t="+Time.realtimeSinceStartupAsDouble.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));}  // on screen
            if(!finishing)return;
            float below=float.NegativeInfinity;foreach(var document in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))if(document.panelSettings!=null&&document.panelSettings!=instance.settings)below=Mathf.Max(below,document.panelSettings.sortingOrder);
            UnityEngine.Debug.Log("DCL_LOADING_LAST_FRAME step="+instance.step.text+" "+instance.percent.text+" overlay_order="+instance.settings.sortingOrder+" other_panels_max="+below+" t="+Time.realtimeSinceStartupAsDouble.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            Active=false;Frames=Time.frameCount;UnityEngine.Scripting.GarbageCollector.GCMode=UnityEngine.Scripting.GarbageCollector.Mode.Enabled;  // collector back to automatic (StartupPhase)
            PlayerLoop.SetPlayerLoop(Resuming(saved));
            foreach(var camera in hidden)if(camera)camera.enabled=true;hidden.Clear();
            instance.backdrop.enabled=false;Destroy(instance.backdrop.gameObject);
            instance.StartCoroutine(instance.FadeOut());
        }

        // Fade from the end of the first frame (StartupPhase first_frame), timed in real seconds since that frame can be long.
        IEnumerator FadeOut()
        {
            do yield return new WaitForEndOfFrame();while(Time.frameCount<=Frames);
            float start=Time.realtimeSinceStartup,a;
            while((a=1-(Time.realtimeSinceStartup-start)/FadeSeconds)>0){root.style.opacity=a;yield return null;}
            Destroy(gameObject);
        }

        void Build()
        {
            // An empty-mask camera only clears behind the overlay while the scene cameras are off.
            backdrop=new GameObject("Loading backdrop").AddComponent<Camera>();backdrop.transform.SetParent(transform,false);
            backdrop.cullingMask=0;backdrop.clearFlags=CameraClearFlags.SolidColor;backdrop.backgroundColor=Backdrop;backdrop.depth=100;backdrop.enabled=false;
            settings=ScriptableObject.CreateInstance<PanelSettings>();settings.name="DCL loading screen";
            settings.themeStyleSheet=Resources.Load<ThemeStyleSheet>("SurgeryTheme");
            settings.scaleMode=PanelScaleMode.ScaleWithScreenSize;settings.referenceResolution=new Vector2Int(1600,1000);
            settings.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;settings.match=.5f;
            settings.sortingOrder=1000;  // above every other panel (the start card's panel is created during loading) until the fade ends
            if(shotPath!=null){shotTarget=new RenderTexture(1600,1000,0,RenderTextureFormat.ARGB32);settings.targetTexture=shotTarget;}
            var document=gameObject.AddComponent<UIDocument>();document.panelSettings=settings;document.sortingOrder=1000;
            root=document.rootVisualElement;root.pickingMode=PickingMode.Ignore;
            font=Localization.Watch(root);
            root.style.position=Position.Absolute;root.style.left=root.style.right=root.style.top=root.style.bottom=0;
            root.style.backgroundColor=backdrop.backgroundColor;root.style.alignItems=Align.Center;root.style.justifyContent=Justify.Center;
            var column=new VisualElement();column.style.width=new Length(52,LengthUnit.Percent);root.Add(column);
            var title=new Label("DCL CT Surgery");title.style.fontSize=56;title.style.unityFontStyleAndWeight=FontStyle.Bold;title.style.color=new Color(.93f,.94f,.95f);title.style.marginBottom=48;title.style.unityTextAlign=TextAnchor.MiddleCenter;column.Add(title);
            var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.justifyContent=Justify.SpaceBetween;row.style.marginBottom=14;column.Add(row);
            step=new Label();percent=new Label();foreach(var label in new[]{step,percent}){label.style.fontSize=30;label.style.color=new Color(.80f,.82f,.85f);row.Add(label);}
            var track=new VisualElement();track.style.height=16;track.style.backgroundColor=new Color(.18f,.19f,.21f);column.Add(track);
            fill=new VisualElement();fill.style.height=new Length(100,LengthUnit.Percent);fill.style.backgroundColor=new Color(.46f,.62f,.74f);track.Add(fill);
            foreach(var corner in new[]{track,fill}){corner.style.borderTopLeftRadius=corner.style.borderTopRightRadius=corner.style.borderBottomLeftRadius=corner.style.borderBottomRightRadius=8;}
            SurgeryUI.CompileTextPath(root);
            Show();
        }

        void Show()
        {
            float progress=total>0?Mathf.Clamp01(done/total):0;
            step.text=labels[Mathf.Min(current+1,labels.Count-1)];percent.text=Mathf.FloorToInt(progress*100)+"%";
            fill.style.width=new Length(progress*100,LengthUnit.Percent);
            if(shotPath!=null&&!shotTaken&&progress>=.5f)shotPending=true;
        }

        // The panel drew into shotTarget at the end of the previous frame.
        void WriteShot()
        {
            shotPending=false;shotTaken=true;var prior=RenderTexture.active;var pixels=new Texture2D(shotTarget.width,shotTarget.height,TextureFormat.RGBA32,false);
            try{RenderTexture.active=shotTarget;pixels.ReadPixels(new Rect(0,0,shotTarget.width,shotTarget.height),0,0);pixels.Apply();File.WriteAllBytes(shotPath,pixels.EncodeToPNG());UnityEngine.Debug.Log("DCL_LOADING_SHOT "+shotPath+" step="+step.text+" "+percent.text);}
            finally{RenderTexture.active=prior;Destroy(pixels);}
        }

        void OnDestroy()
        {
            if(instance==this)instance=null;
            if(settings!=null)Destroy(settings);if(font!=null)Destroy(font);if(shotTarget!=null)shotTarget.Release();
        }
    }
}
