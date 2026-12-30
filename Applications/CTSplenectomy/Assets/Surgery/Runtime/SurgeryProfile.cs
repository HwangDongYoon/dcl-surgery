using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace DCL.Surgery
{
    public sealed class SurgeryProfile
    {
        [Serializable] class Document {public int schemaVersion;public string profileVersion;public Parameter[] parameters;public Source[] sources;}
        [Serializable] class Source {public string id,sourceSpecies;}
        [Serializable] class Parameter {public string id,unit,classification,sourceId,rationale,uncertainty,consumer,version;public float value,minimum,maximum;public Parameter Copy()=>(Parameter)MemberwiseClone();}
        [Serializable] class FitClasses {public FitAxis[] point;public string[] length;}
        [Serializable] class FitAxis {public string id,axis;}
        // CT-to-patient fit (loop Q5 a). With -surgeryCTFit the CT frame grows by ct.fit.scale about ct.fit.pivot, where the CT body rests on
        // the fixed table: CT meshes, the CT-scale patient parts and the metre inputs listed in CTFitClasses follow; real-size inputs stay.
        // Q6 (user decision 2026-11-04): players run fitted unless -surgeryCTFitOff. Editor tools stay opt-in (-surgeryCTFit) because the
        // proxy, cavity and rest bakers write unfitted data that the runtime maps into the fitted frame.
#if UNITY_EDITOR
        public static readonly bool CTFitRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCTFit")>=0;
#else
        public static readonly bool CTFitRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCTFitOff")<0;
#endif
        // The Pharaoh Hound (issue #178) keeps its real size; the CT frame takes ct.fit.pharaoh_scale about ct.fit.pharaoh_pivot instead.
        // The golden (V59) exterior rests at a different height and depth than the CT-scale body, so it has its own fixed point (ct.fit.v59_pivot).
        public float FitScale {get;private set;}=1;
        public bool PharaohFit {get;private set;}
        public Vector3 FitPivot {get;private set;}
        public Vector3 FitPoint(Vector3 p)=>CTFitRequested?FitPivot+(p-FitPivot)*FitScale:p;
        // #225 far wall (2026-12-15, user: "Add CT pitch"): the patient's ventral skin rises cranially over the cut while the uniform fit
        // left the CT block level (the CT dog was scanned prone), so the organ tops lay 1-14 cm under the skin. After the fit the CT block
        // (organ, bone and CT body meshes, the bowel loops and the derived organ display; not the CTFitClasses inputs, which stay on
        // FitPoint) turns by ct.fit.<patient>_pitch degrees about the x axis through (0, ct.fit.<patient>_pitch_pivot.y, .z) in the fitted
        // frame, + raising the cranial (+z) end. OrganFit maps unfitted CT points; OrganPoint(p) is OrganFit(p).
        public float FitPitch {get;private set;}
        public Vector3 PitchPivot {get;private set;}
        // The CT meshes and volume are stored with +x = column index increasing = the patient's right (gallbladder, caudal vena cava and the more
        // cranial kidney lie there). In Unity's left-handed frame a patient on its back with its head at +z has its left at +x, so the CT block
        // is mirrored in x once, here; the pivots and pitch axis lie on x = 0. OrganTurn is the rotation part, OrganWinding keeps faces outward.
        public static readonly bool CTSidesMirrored=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCTSidesOff")<0;
        public Quaternion OrganTurn=>CTFitRequested?PitchTurn:Quaternion.identity;
        public static void OrganWinding(int[] triangles){if(CTSidesMirrored)for(int i=0;i<triangles.Length;i+=3)(triangles[i],triangles[i+1])=(triangles[i+1],triangles[i]);}
        Quaternion PitchTurn=>Quaternion.AngleAxis(-FitPitch,Vector3.right);
        public Matrix4x4 OrganFit=>(CTFitRequested?Matrix4x4.Translate(PitchPivot)*Matrix4x4.Rotate(PitchTurn)*Matrix4x4.Translate(-PitchPivot)*Matrix4x4.Translate(FitPivot)*Matrix4x4.Scale(Vector3.one*FitScale)*Matrix4x4.Translate(-FitPivot):Matrix4x4.identity)*Matrix4x4.Scale(new Vector3(CTSidesMirrored?-1:1,1,1));
        public Vector3 OrganPoint(Vector3 p){if(CTSidesMirrored)p.x=-p.x;return CTFitRequested?PitchPivot+PitchTurn*(FitPoint(p)-PitchPivot):p;}
        readonly Dictionary<string,Parameter> parameters=new Dictionary<string,Parameter>();
        // Players parse and validate the ~1 MB registry once and copy the validated parameters per Load (repo audit P-1, 2026-11-23).
        // The fit and the override below still run on every Load as before, so each caller gets the same values it did.
        // The editor still parses on every call, because an edited registry is reimported without a domain reload.
        // ponytail: player-only cache; add an import hook if editor tools ever need the speed.
#if !UNITY_EDITOR
        static Dictionary<string,Parameter> validated;
#endif
        public static SurgeryProfile Load()
        {
            var result=new SurgeryProfile();
#if UNITY_EDITOR
            result.Parse();
#else
            if(validated==null){var parsed=new SurgeryProfile();parsed.Parse();validated=parsed.parameters;}
            foreach(var p in validated.Values)result.parameters.Add(p.id,p.Copy());
#endif
            if(CTFitRequested)result.ApplyFit();
            // -surgeryParamOverride id=value;id=value: development-only look tuning without a rebuild; the shipped registry is unchanged.
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryParamOverride");
            if(at>=0&&at+1<args.Length&&Debug.isDebugBuild)foreach(var pair in args[at+1].Split(';'))
            {
                var kv=pair.Split('=');if(kv.Length!=2||!result.parameters.TryGetValue(kv[0].Trim(),out var target)||!float.TryParse(kv[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float value)||!float.IsFinite(value)||value<target.minimum||value>target.maximum)throw new ArgumentException("Invalid or out-of-range -surgeryParamOverride entry: "+pair);
                Debug.Log("DCL_PARAM_OVERRIDE "+target.id+" "+target.value+" -> "+value);target.value=value;
            }
            return result;
        }
        void Parse()
        {
            var asset=Resources.Load<TextAsset>("SurgeryProfile");if(asset==null)throw new InvalidDataException("Surgery input registry missing");
            var document=JsonUtility.FromJson<Document>(asset.text);if(document==null||document.schemaVersion!=1||string.IsNullOrEmpty(document.profileVersion)||document.parameters==null)throw new InvalidDataException("Surgery input registry schema");
            if(document.sources==null)throw new InvalidDataException("Surgery input sources missing");
            // human_proxy is accepted only from a human source and measured only from a dog source (H120).
            var sources=new HashSet<string>();var humanSources=new HashSet<string>();var dogSources=new HashSet<string>();foreach(var source in document.sources){if(source==null||string.IsNullOrEmpty(source.id)||!sources.Add(source.id))throw new InvalidDataException("Invalid surgery source");if(source.sourceSpecies=="human")humanSources.Add(source.id);if(source.sourceSpecies=="dog")dogSources.Add(source.id);}
            var units=new HashSet<string>{"m","s","deg","deg_per_px","linear_rgb","ratio","relative_intensity","cycles_per_m","pi_ratio","per_s","px","count","kg","ml_per_kg","ml_per_kg_min","mmHg","per_min"};
            // Each parameter's version is the profileVersion of its last change (key-only versioning, 2026-11-19), so it need not equal the current one.
            foreach(var p in document.parameters)
            {
                if(p==null||string.IsNullOrEmpty(p.id)||string.IsNullOrEmpty(p.unit)||string.IsNullOrEmpty(p.sourceId)||string.IsNullOrEmpty(p.rationale)||string.IsNullOrEmpty(p.uncertainty)||string.IsNullOrEmpty(p.consumer)||string.IsNullOrEmpty(p.version)||
                    (p.classification!="engineering"&&p.classification!="legacy_contract"&&!(p.classification=="human_proxy"&&humanSources.Contains(p.sourceId))&&!(p.classification=="measured"&&dogSources.Contains(p.sourceId)))||float.IsNaN(p.value)||float.IsInfinity(p.value)||float.IsNaN(p.minimum)||float.IsInfinity(p.minimum)||float.IsNaN(p.maximum)||float.IsInfinity(p.maximum)||p.minimum>p.value||p.maximum<p.value||parameters.ContainsKey(p.id)||!sources.Contains(p.sourceId)||!units.Contains(p.unit)||(p.unit=="linear_rgb"&&(p.value<0||p.value>1))||((p.unit=="px"||p.unit=="count")&&(p.value<=0||p.value!=Mathf.Floor(p.value))))throw new InvalidDataException("Invalid surgery input "+(p==null?"null":p.id));
                parameters.Add(p.id,p);
            }
        }
        void ApplyFit()
        {
            bool pharaoh=PatientChoice.IsPharaoh;PharaohFit=pharaoh;var who=PatientChoice.Current;FitScale=Get("ct.fit."+who+"_scale","ratio");FitPivot=Vector("ct.fit."+who+"_pivot","m");FitPitch=Get("ct.fit."+who+"_pitch","deg");PitchPivot=new Vector3(0,Get("ct.fit."+who+"_pitch_pivot.y","m"),Get("ct.fit."+who+"_pitch_pivot.z","m"));  // issue #125: golden keys from its own export fit
            var asset=Resources.Load<TextAsset>("CTFitClasses");if(asset==null)throw new InvalidDataException("CT fit classes missing");
            var classes=JsonUtility.FromJson<FitClasses>(asset.text);if(classes?.point==null||classes.length==null)throw new InvalidDataException("CT fit classes schema");
            void Map(string id,Func<float,float> f){if(!parameters.TryGetValue(id,out var p)||p.unit!="m")throw new InvalidDataException("CT fit input: "+id);p.value=f(p.value);p.minimum=f(p.minimum);p.maximum=f(p.maximum);}
            foreach(var e in classes.point)
            {int axis=e.axis=="x"?0:e.axis=="y"?1:e.axis=="z"?2:-1;if(axis<0)throw new InvalidDataException("CT fit axis: "+e.id);float c=FitPivot[axis];Map(e.id,v=>c+(v-c)*FitScale);}
            foreach(var id in classes.length)Map(id,v=>v*FitScale);
        }
        public float Get(string id,string unit)
        {if(!parameters.TryGetValue(id,out var p)||p.unit!=unit)throw new InvalidDataException("Missing or incorrectly unit-tagged surgery input: "+id+" / "+unit);return p.value;}
        public Vector2 Range(string id,string unit){Get(id,unit);var p=parameters[id];return new Vector2(p.minimum,p.maximum);}
        public Vector3 Vector(string id,string unit)=>new Vector3(Get(id+".x",unit),Get(id+".y",unit),Get(id+".z",unit));
        public Color Color(string id)=>new Color(Get(id+".r","linear_rgb"),Get(id+".g","linear_rgb"),Get(id+".b","linear_rgb"));
    }
}
