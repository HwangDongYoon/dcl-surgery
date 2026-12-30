using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // Reuses our own Blender scene. All transforms are exported and hash-recorded.
    public sealed class ExistingSurgicalScene : MonoBehaviour
    {
        [Serializable] class Manifest { public Part[] records;public float[] operative_field_center_unity_m,breathing_ports_unity_m,breathing_port_directions,monitor_cable_ports_unity_m,clock_centre_unity_m; }
        [Serializable] class Part { public string name,file,category;public float[] color;public float roughness,metallic; }
        readonly List<GameObject> cloth=new List<GameObject>(), patient=new List<GameObject>(),proxies=new List<GameObject>(),mayo=new List<GameObject>();
        readonly List<Renderer> roomWalls=new List<Renderer>(),roomTrims=new List<Renderer>(),station=new List<Renderer>();List<Renderer> bandWalls;AnaesthesiaStation anaesthesia;
        // Furnishing of the room (tools/ct_splenectomy/operating_room.py), by item: the records of one item differ in the last word, the material.
        readonly Dictionary<string,List<Renderer>> furnishing=new Dictionary<string,List<Renderer>>();readonly Dictionary<string,Material> furnishingMaterials=new Dictionary<string,Material>();
        SurfaceProjection patientSurface,clothSurface,tableSurface;
        public SurfaceProjection PatientProjection=>patientSurface;
        readonly List<GameObject> workingTables=new List<GameObject>();
        // The side rails stand 2.75 cm out from the tabletop, so cloth hanging over the edge lies on them (#225 review D2, 2026-12-23).
        readonly List<GameObject> tableRails=new List<GameObject>();
        // Patient supports on the tabletop (the Pharaoh vacuum positioner, issue #212): part of the table surface the drape rests on.
        readonly List<MeshFilter> tableSupports=new List<MeshFilter>();
        public void AddTableSupport(MeshFilter support){tableSupports.Add(support);}
        Material operativeSkin,coat;
        public bool CutawaySynchronized=>!Available||(coat.GetFloat("_Open")==operativeSkin.GetFloat("_Open")&&coat.GetFloat("_Anatomy")==operativeSkin.GetFloat("_Anatomy"));
        public bool PracticeMayoVisible=>mayo.Exists(g=>g.activeInHierarchy);
        public bool LegacyClothVisible=>cloth.Exists(g=>g.activeInHierarchy);
        public void BuildProjection(float binSize,PatientVisualBridge replacement=null){var nextPatient=new SurfaceProjection(binSize);var nextCloth=new SurfaceProjection(binSize);var nextTable=new SurfaceProjection(binSize);foreach(var table in workingTables)nextTable.Add(table.GetComponent<MeshFilter>());foreach(var rail in tableRails)nextTable.Add(rail.GetComponent<MeshFilter>());foreach(var support in tableSupports)nextTable.Add(support);if(replacement!=null){foreach(var filter in replacement.SurfaceFilters())nextPatient.Add(filter);}else foreach(var p in patient)nextPatient.Add(p.GetComponent<MeshFilter>());foreach(var c in cloth)nextCloth.Add(c.GetComponent<MeshFilter>());patientSurface=nextPatient;clothSurface=nextCloth;tableSurface=nextTable;}
        // The CT skin can end inside the drape window (default patient: CT body to z 0.25 m, window head tip at 0.28 m) while the non-CT
        // proxy filling the gap lies about 2 cm lower, so the CT body's end face stood up in the window as a cream wall (user decision
        // 2026-11-19: reshape the proxy). Top-facing proxy vertices inside the window ellipse that lie beyond the CT skin are raised to the CT
        // skin height at its nearest edge along z, so the skin continues level there; the proxy under the drape is unchanged.
        public int ContinueSkinOverProxies(Rect window,float fieldZ,float step)
        {
            var skinSurface=new SurfaceProjection(step);foreach(var obj in patient)if(!proxies.Contains(obj))skinSurface.Add(obj.GetComponent<MeshFilter>());
            int raised=0;
            foreach(var obj in proxies)
            {
                var mesh=obj.GetComponent<MeshFilter>().sharedMesh;var v=mesh.vertices;var n=mesh.normals;var frame=obj.transform;bool changed=false;
                for(int i=0;i<v.Length;i++)
                {
                    var p=frame.TransformPoint(v[i]);float ex=(p.x-window.center.x)/(window.width/2),ez=(p.z-window.center.y)/(window.height/2);if(ex*ex+ez*ez>1||frame.TransformDirection(n[i]).y<=0||float.IsFinite(skinSurface.Height(p.x,p.z)))continue;
                    float edge=float.NegativeInfinity,toward=Mathf.Sign(fieldZ-p.z);
                    for(float z=p.z;Mathf.Abs(z-p.z)<=window.height&&!float.IsFinite(edge);z+=toward*step)edge=skinSurface.Height(p.x,z);
                    if(float.IsFinite(edge)&&edge>p.y){p.y=edge;v[i]=frame.InverseTransformPoint(p);changed=true;raised++;}
                }
                if(changed){mesh.vertices=v;mesh.RecalculateNormals();mesh.RecalculateBounds();}
            }
            return raised;
        }
        public IEnumerable<MeshFilter> PatientFilters(){foreach(var obj in patient)yield return obj.GetComponent<MeshFilter>();}
        internal void RebuildPatientProjection(float binSize,PatientVisualBridge replacement,IEnumerable<MeshFilter> changed,SurfaceProjection.Moved moved=null)
        {if(patientSurface==null){patientSurface=new SurfaceProjection(binSize);patientSurface.BeginChangeCapture();foreach(var filter in replacement!=null?replacement.SurfaceFilters():PatientFilters())patientSurface.Add(filter);}else{patientSurface.BeginChangeCapture();foreach(var filter in changed)patientSurface.Refresh(filter,moved);}}
        public float TableHeight(float x,float z)=>tableSurface?.Height(x,z)??float.NegativeInfinity;
        public float PatientHeight(float x,float z)=>patientSurface?.Height(x,z)??float.NegativeInfinity;
        public float PatientHeightAbove(float x,float z,float floor)=>patientSurface?.HeightAbove(x,z,floor)??floor;
        public float SupportHeight(float x,float z)=>Mathf.Max(PatientHeight(x,z),clothSurface?.Height(x,z)??float.NegativeInfinity);
        public bool Available {get;private set;}
        public float FieldZ {get;private set;}
        public float FloorY {get;private set;}=float.NegativeInfinity;
        // The CT-scale patient, its limb/head proxies and the legacy drape follow the CT fit; the room, table and Mayo stand keep their size.
        public Bounds WorkingTableBounds{get{var b=workingTables[0].GetComponent<Renderer>().bounds;foreach(var table in workingTables)b.Encapsulate(table.GetComponent<Renderer>().bounds);return b;}}
        public Bounds[] TableRailBounds=>Array.ConvertAll(tableRails.ToArray(),rail=>rail.GetComponent<Renderer>().bounds);
        public void Load(Material skin,SurgeryProfile profile=null)
        {
            var manifest=Resources.Load<TextAsset>("ExistingScene/manifest");if(manifest==null)return;
            var d=JsonUtility.FromJson<Manifest>(manifest.text);var c=d.operative_field_center_unity_m;Vector3 Fit(Vector3 p)=>profile==null?p:profile.FitPoint(p);var organTurn=profile==null?Quaternion.identity:profile.OrganTurn;FieldZ=Fit(new Vector3(c[0],c[1],c[2])).z;skin.SetFloat("_FieldZ",FieldZ);
            skin.color=Color.white;skin.SetTexture("_MainTex",Resources.Load<Texture2D>("ExistingScene/Textures/Skin"));skin.SetTexture("_CoatTex",Resources.Load<Texture2D>("ExistingScene/Textures/Coat"));skin.SetFloat("_UseTextures",1);
            operativeSkin=skin;coat=new Material(skin);coat.SetFloat("_Prepared",0);coat.SetFloat("_PoreContrast",0);coat.SetFloat("_RimWidth",0);
            foreach(var part in d.records)
            {
                var bytes=Resources.Load<TextAsset>("ExistingScene/"+part.file).bytes;
                using(var reader=new BinaryReader(new MemoryStream(bytes)))
                {
                    int nv=reader.ReadInt32(),ni=reader.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||bytes.Length!=8L+nv*24L+ni*4L)throw new InvalidDataException("Existing scene mesh payload");
                    var v=new Vector3[nv];var n=new Vector3[nv];var t=new int[ni];
                    bool fit=part.category=="skin"||part.category=="proxy"||part.category=="drape";
                    // The CT patient body is part of the CT block, so it takes the #225 pitch with the organs (ultrasound wall); the rest keep FitPoint.
                    bool ctBody=fit&&profile!=null&&part.name.StartsWith("CT patient body");
                    StartupCache.ReadInto(reader,v);if(fit)for(int i=0;i<nv;i++)v[i]=ctBody?profile.OrganPoint(v[i]):Fit(v[i]);
                    StartupCache.ReadInto(reader,n);if(ctBody)for(int i=0;i<nv;i++){if(SurgeryProfile.CTSidesMirrored)n[i].x=-n[i].x;n[i]=organTurn*n[i];}
                    StartupCache.ReadInto(reader,t);if(ctBody)SurgeryProfile.OrganWinding(t);
                    // The room's boxes share one vertex between the three faces of a corner, so their normals leaned 55 degrees and every face was shaded
                    // in two triangles: bright wedges on the cabinet doors (N181). Each face gets corners of its own.
                    if(part.category=="environment"&&nv==8)
                    {
                        // A real edge is never sharp: it is rounded and catches the light in a line several pixels wide, not one that flickers.
                        var box=new Bounds(v[0],Vector3.zero);foreach(var p in v)box.Encapsulate(p);RoundedBox(box,EdgeRadius(part.name),out v,out n,out t);
                        // The edges of a cabinet door face the lamp and drew a white line one or two pixels wide, broken into dashes (N187). On a real cabinet
                        // they stand in the narrow gap beside the frame, out of the light: they are shaded as if they turned towards the floor.
                        if(part.name.Contains(" cabinet front "))for(int i=0;i<n.Length;i++)n[i]=new Vector3(n[i].x,-Mathf.Sqrt(n[i].y*n[i].y+n[i].z*n[i].z),0);
                    }
                    // The foot of a wall that the lamps do not face went from the light of the floor to near black within a hand's width (N272). It is shaded as if
                    // it leaned back by about 20 degrees. Not more: the wear picture is laid on by the same direction and was drawn out into hairs at 45 degrees.
                    if(part.name.EndsWith(" cove",StringComparison.Ordinal))for(int i=0;i<n.Length;i++)n[i]=(n[i]+.4f*Vector3.up).normalized;
                    // The new fronts have the same edges as the preserved ones above.
                    if(part.name.EndsWith(" front",StringComparison.Ordinal))for(int i=0;i<n.Length;i++)if(Mathf.Abs(n[i].x)<.99f)n[i]=new Vector3(n[i].x,-Mathf.Sqrt(n[i].y*n[i].y+n[i].z*n[i].z),0);
                    // Pellets pressed against the clear wall are shaded mostly as one packed surface; each with its full own shading read as picture noise (N271).
                    if(part.name.EndsWith(" granules",StringComparison.Ordinal))
                    {
                        var packed=new Bounds(v[0],Vector3.zero);foreach(var p in v)packed.Encapsulate(p);
                        for(int i=0;i<n.Length;i++){var off=v[i]-packed.center;bool above=off.y>packed.extents.y-.024f;var outward=above?Vector3.up:new Vector3(off.x,0,off.z).normalized;n[i]=Vector3.Lerp(n[i],outward,.72f).normalized;}
                    }
                    // The housing under the tabletop is steel like the column below it (N274).
                    if(part.name.Contains(" table under housing")){part.color=new[]{.55f,.57f,.58f,1};part.roughness=.46f;part.metallic=.85f;}
                    if(part.name=="Room leads grey")part.roughness=.78f; // the mains lead on the floor: a sharp white line along its middle made it a steel rod (N981)
                    if(part.name.Contains(" table foot")){part.color=new[]{.20f,.21f,.215f,1};part.roughness=.7f;part.metallic=0;} // painted: as bare steel its glare showed as white blocks beside the column (N293)
                    var mesh=new Mesh{name=part.name,indexFormat=IndexFormat.UInt32};mesh.vertices=v;mesh.normals=n;mesh.triangles=t;mesh.RecalculateBounds();
                    var obj=new GameObject(part.name);obj.transform.SetParent(transform,false);obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                    // The cabinet stands against the wall trim: with a gap behind it, its front edge cut into the top of the Pharaoh's operative view.
                    if(profile!=null&&part.name.Contains(" cabinet "))obj.transform.localPosition=new Vector3(profile.Get("room.cabinet_shift_x","m"),0,0);
                    var renderer=obj.AddComponent<MeshRenderer>();renderer.shadowCastingMode=ShadowCastingMode.TwoSided;
                    if(part.category=="environment"&&part.name.EndsWith(" wall",StringComparison.Ordinal))roomWalls.Add(renderer);
                    if(part.category=="environment"&&part.name.EndsWith(" trim",StringComparison.Ordinal))roomTrims.Add(renderer);
                    if(part.name.StartsWith("Anaesthesia ",StringComparison.Ordinal))station.Add(renderer);
                    // Plain boxes; the column of "Room table", the fronts of "Room far side" and the window of "Room back entrance" stand in their place (N269, N270, N755).
                    if(part.name.Contains(" table pedestal")||part.name.EndsWith("OR326 door window",StringComparison.Ordinal)||part.name.Contains(" cabinet front ")||part.name.Contains(" cabinet handle"))renderer.enabled=false;
                    if(part.name.EndsWith(" granules",StringComparison.Ordinal))renderer.shadowCastingMode=ShadowCastingMode.Off; // pellets shading each other drew black dots (N231); their canister casts the shadow
                    if(part.name.StartsWith("Room ",StringComparison.Ordinal))
                    {
                        string item=part.name.Substring(0,part.name.LastIndexOf(' '));List<Renderer> group=null;if(item!="Room table"&&!furnishing.TryGetValue(item,out group))furnishing[item]=group=new List<Renderer>();group?.Add(renderer);
                        renderer.shadowCastingMode=!FurnishingShadow(item)?ShadowCastingMode.Off:item=="Room stool"?ShadowCastingMode.TwoSided:ShadowCastingMode.On; // its lit upper side alone let a thin arc of light through beside the piping of the seat (N641)
                    }
                    // The lamps hang inside the room, so its shell and the cabinet against it stop none of their light. As casters they laid a straight dark
                    // wedge over the floor (N55, N113), and it jumped when a wall in front of the camera was hidden.
                    if(part.category=="environment"&&(part.name.EndsWith(" wall",StringComparison.Ordinal)||part.name.EndsWith(" trim",StringComparison.Ordinal)||part.name.Contains(" door ")||part.name.Contains(" cabinet ")))renderer.shadowCastingMode=ShadowCastingMode.Off;
                    if(part.name.StartsWith("Room ",StringComparison.Ordinal))Furnish(part,renderer,profile);
                    else if(part.category=="skin")renderer.sharedMaterial=skin;
                    else if(part.category=="proxy")renderer.sharedMaterial=coat;
                    else{var mat=new Material(Shader.Find(part.category=="environment"&&!part.name.EndsWith(" glass",StringComparison.Ordinal)&&!part.name.EndsWith(" screen",StringComparison.Ordinal)?"DCL/RoomSurface":"DCL/StandardLit"));Wear(mat,part);float shade=profile==null?1:part.name.EndsWith(" floor",StringComparison.Ordinal)?profile.Get("room.floor_shade","ratio"):part.name.Contains("working tabletop")?profile.Get("room.table_shade","ratio"):FacesLamps(part.name)||part.name.Contains(" cabinet body")?profile.Get("room.side_wall_shade","ratio"):1;mat.color=new Color(part.color[0]*shade,part.color[1]*shade,part.color[2]*shade,part.color[3]).gamma;mat.SetFloat("_Glossiness",1-(profile!=null&&part.name.Contains("working tabletop")?profile.Get("room.table_roughness","ratio"):part.name.Contains(" cabinet top")?.5f:part.roughness)); /* worktop: the lamp on its front edge was a line two pixels wide that broke into dashes (N936); duller, it is wider and weaker */mat.SetFloat("_Metallic",part.metallic);if(part.category=="drape")mat.SetFloat("_Breathe",1);renderer.sharedMaterial=mat;} // drape on the patient breathes with the skin (#225)
                    if(renderer.sharedMaterial.shader.name=="DCL/RoomSurface"||part.name.EndsWith(" glass",StringComparison.Ordinal)||part.name.EndsWith(" film",StringComparison.Ordinal))mirrors.Add(renderer);
                    if(part.category=="drape")cloth.Add(obj);
                    if(part.category=="environment"&&part.name.Contains("working tabletop")){workingTables.Add(obj);if(profile!=null){RailShade(obj,profile);renderer.sharedMaterial.SetFloat("_ShadowEdge",profile.Get("cloth.shadow_edge","m"));}}
                    if(part.category=="environment"&&part.name.Contains("table side rail"))tableRails.Add(obj);
                    // The foot of the table and the cloths of the room: the shadow of the tabletop and of the bucket's rim ended on them as if ruled (N706, N718).
                    if(profile!=null&&part.category=="environment"&&(part.name.EndsWith(" table foot",StringComparison.Ordinal)||part.name.EndsWith(" cloth",StringComparison.Ordinal)||part.name.EndsWith(" linen",StringComparison.Ordinal)||part.name.StartsWith("Room ",StringComparison.Ordinal)&&(part.name.EndsWith(" grey",StringComparison.Ordinal)||part.name.EndsWith(" tubing",StringComparison.Ordinal))))renderer.sharedMaterial.SetFloat("_ShadowEdge",profile.Get("room.floor_shadow_edge","m"));
                    if(part.category=="environment"&&part.name.EndsWith(" floor",StringComparison.Ordinal)){FloorY=renderer.bounds.max.y;if(profile!=null)renderer.sharedMaterial.SetFloat("_ShadowEdge",profile.Get("room.floor_shadow_edge","m"));}
                    if(part.category=="skin"||part.category=="proxy")patient.Add(obj);if(part.category=="proxy")proxies.Add(obj);
                    if(part.name.StartsWith("Mayo stand ",StringComparison.Ordinal))mayo.Add(obj);
                }
            }
            Available=true;if(profile!=null)anaesthesia=AnaesthesiaStation.Create(gameObject,profile,station,d.breathing_ports_unity_m,d.breathing_port_directions,d.monitor_cable_ports_unity_m);RoomLife.Create(gameObject,d.clock_centre_unity_m);
        }
        // Lamps as wide as the real ones blur the 3 cm gap between tabletop and rail away; here it drew one thin bright line into the table's shadow (N273).
        // Without the shadow of the rail, the ropes tied to it and its brackets drew loose curls and dots on the floor (N473). An unseen copy of the tabletop,
        // 5 cm wider on each side, closes the gap. It stands lower along the light, under the housing, and shades nothing of the table.
        static void RailShade(GameObject table,SurgeryProfile profile)
        {
            var way=Quaternion.Euler(profile.Vector("light.key_rotation","deg"))*Vector3.forward;if(way.y>-.2f)return;
            var shade=new GameObject("Table rail shade");shade.transform.SetParent(table.transform,false);shade.transform.localPosition=way*(.135f/-way.y);shade.transform.localScale=new Vector3(1.167f,1,1);
            shade.AddComponent<MeshFilter>().sharedMesh=table.GetComponent<MeshFilter>().sharedMesh;var r=shade.AddComponent<MeshRenderer>();r.sharedMaterial=table.GetComponent<MeshRenderer>().sharedMaterial;r.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
        }
        // #225: once the spleen is out, the Mayo stand carries the specimen tray beside the table. Its plate moves by shift, which leaves its underside
        // at the given height, and the base moves with it on the floor while the pole takes up the difference and ends level with the plate. There the post
        // stands beside the plate (poleGap from its caudal edge) and an arm holds the plate, as on a real Mayo stand: right under the plate the overview
        // never showed what carries it. The start screen keeps the original place.
        Bounds MayoPart(string part){foreach(var p in mayo)if(p.name.StartsWith("Mayo stand "+part,StringComparison.Ordinal))return p.GetComponent<MeshFilter>().sharedMesh.bounds;throw new InvalidDataException("Mayo stand part missing: "+part);}
        public Bounds MayoPlate=>MayoPart("tray");
        public Vector3 MayoPostShift(float poleGap){var pole=MayoPart("pole");return new Vector3(0,0,MayoPlate.min.z-poleGap-pole.extents.z-pole.center.z);}
        Vector3 specimenShift,postShift;GameObject[] standDress=Array.Empty<GameObject>();
        public Bounds SetSpecimenStand(Vector3 shift,float poleGap,params GameObject[] dress) // dress: sterile cover and arm, shown with the tray
        {specimenShift=shift;postShift=MayoPostShift(poleGap);standDress=dress;var pole=MayoPart("pole");pole.center+=postShift+new Vector3(shift.x,0,shift.z);return pole;}
        void PlaceMayo(bool specimen)
        {
            foreach(var part in standDress)part.SetActive(specimen);
            foreach(var part in mayo)
            {
                var shift=specimen?specimenShift:Vector3.zero;var t=part.transform;t.localScale=Vector3.one;
                if(part.name.StartsWith("Mayo stand tray",StringComparison.Ordinal))part.GetComponent<Renderer>().enabled=!specimen; // the cover's bend is rounder than the plate's sharp edge
                else
                {
                    float rise=shift.y;shift.y=0;if(specimen)shift+=postShift;
                    if(part.name.StartsWith("Mayo stand pole",StringComparison.Ordinal))
                    {var b=part.GetComponent<MeshFilter>().sharedMesh.bounds;float foot=specimen?.30f:0,stretch=specimen?(b.size.y+rise-MayoPlate.extents.y-foot)/b.size.y:1;t.localScale=new Vector3(1,stretch,1);shift.y=b.min.y*(1-stretch)+foot;} // it slides in the outer tube of the foot, whose clamp stands 45 cm above the floor (N961)
                }
                t.localPosition=shift;
            }
        }
        public void Apply(int stage,int completed,bool home,bool replacementPatient,bool specimen)
        {
            // The filled exterior under the CT skin must receive the same opening/anatomy state.
            // Otherwise its uncut ivory surface covers the cavity and discovered organs.
            // The proxy also takes the skin's preparation state (clip and prep regions by world position), so where it continues the skin
            // inside the drape window it looks like the prepared skin around it; elsewhere it stays the plain coat. Pores and wound rim stay off.
            if(Available){coat.CopyPropertiesFromMaterial(operativeSkin);coat.SetFloat("_PoreContrast",0);coat.SetFloat("_RimWidth",0);}
            foreach(var c in cloth)c.SetActive(home&&!replacementPatient);foreach(var p in patient)p.SetActive(!replacementPatient);PlaceMayo(!home&&specimen);foreach(var stand in mayo)stand.SetActive(!home&&specimen); // the bare plate on the start page looked like a floating board (N114)
        }
        // Steel, chrome and paint of the room mirror the room itself, drawn once into a small cube map from above the table; before, they mirrored the
        // open sky that the wet tissue needs and looked like grey paint (N233). Only the renderers of the room look up this probe, through their anchor;
        // tissue, drapes and instruments keep theirs.
        readonly List<Renderer> mirrors=new List<Renderer>();RenderTexture roomMirror;bool mirrored;
        void MirrorRoom()
        {
            mirrored=true;if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)return;
            LeaveOut("-surgeryRoomOff",r=>r.forceRenderingOff=true);LeaveOut("-surgeryRoomShadowOff",r=>r.shadowCastingMode=ShadowCastingMode.Off);
            var anchor=new GameObject("Room mirror").transform;anchor.SetParent(transform,false);anchor.position=new Vector3(0,-50,0);
            roomMirror=new RenderTexture(128,128,16,RenderTextureFormat.ARGBHalf){name="Room mirror",dimension=TextureDimension.Cube,useMipMap=true,autoGenerateMips=true,filterMode=FilterMode.Trilinear};
            var eye=new GameObject("Room mirror eye").AddComponent<Camera>();eye.enabled=false;eye.transform.position=new Vector3(0,.8f,.1f);eye.nearClipPlane=.05f;eye.farClipPlane=10;eye.clearFlags=CameraClearFlags.SolidColor;eye.backgroundColor=Color.black;eye.allowHDR=true;
            // Only the room is drawn: from above, patient and drapes filled the lower half and laid their green on the sides of the steel table (N293).
            // The black mat at the learner's feet stays out too: seen from one point for the whole room, it stood as a square blot on the corner of a tray two metres away (N814).
            var room=new HashSet<Renderer>(mirrors.FindAll(r=>r.name!="Room floor mat"));var hidden=new List<Renderer>();foreach(var other in FindObjectsByType<Renderer>())if(!other.forceRenderingOff&&!room.Contains(other)){other.forceRenderingOff=true;hidden.Add(other);}
            // Dull while it is drawn: the lamp glared on the floor beside the table eight times as bright as the floor, and every lower edge of steel mirrored that as a white line (N454).
            var gloss=new Dictionary<Material,float>();foreach(var r in mirrors)foreach(var m in r.sharedMaterials)if(m!=null&&m.HasProperty("_Glossiness")&&!gloss.ContainsKey(m)){gloss[m]=m.GetFloat("_Glossiness");m.SetFloat("_Glossiness",0);}
            bool drawn;try{drawn=eye.RenderToCubemap(roomMirror);}finally{foreach(var other in hidden)other.forceRenderingOff=false;foreach(var m in gloss)m.Key.SetFloat("_Glossiness",m.Value);}
            Debug.Log($"DCL_ROOM_MIRROR rendered={drawn} hidden={hidden.Count}");Destroy(eye.gameObject);
            var probe=anchor.gameObject.AddComponent<ReflectionProbe>();probe.mode=ReflectionProbeMode.Custom;probe.customBakedTexture=roomMirror;probe.size=Vector3.one;probe.importance=10;
            foreach(var r in mirrors)r.probeAnchor=anchor;
        }
        void OnDestroy(){if(roomMirror!=null)Destroy(roomMirror);}
        // For timing only: -surgeryRoomOff "Room table|Anaesthesia granules" leaves out the parts whose names start so, -surgeryRoomShadowOff only their shadows.
        void LeaveOut(string flag,Action<Renderer> off)
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,flag);if(at<0||at+1>=args.Length)return;int count=0;
            foreach(var r in GetComponentsInChildren<Renderer>(true))foreach(var start in args[at+1].Split('|'))if(r.name.StartsWith(start,StringComparison.Ordinal)){off(r);count++;break;}
            Debug.Log($"DCL_ROOM_OFF {flag} {args[at+1]} renderers={count}");
        }
        public void UpdateCameraOcclusion(Vector3 origin,Vector3 focus)
        {
            if(!mirrored)MirrorRoom();
            // Public overview can sit outside the preserved room; remove only the intervening wall.
            var direction=focus-origin;var ray=new Ray(origin,direction);float distance=direction.magnitude;
            foreach(var wall in roomWalls)wall.enabled=!(wall.bounds.IntersectRay(ray,out float hit)&&hit<distance);
            if(anaesthesia!=null)anaesthesia.Clear(ray,distance);
            foreach(var item in furnishing.Values)
            {
                var b=item[0].bounds;foreach(var r in item)b.Encapsulate(r.bounds);bool clear=!(b.IntersectRay(ray,out float hit)&&hit<distance);
                foreach(var r in item)r.enabled=clear;
            }
            // The band goes with its wall: a view from outside took the wall away and left the band in the air (N725).
            bandWalls??=roomTrims.ConvertAll(t=>roomWalls.Find(w=>w.name==t.name.Replace(" band trim"," wall").Replace(" trim"," wall")));
            for(int i=0;i<roomTrims.Count;i++)if(bandWalls[i]!=null)roomTrims[i].enabled=bandWalls[i].enabled;
        }
        // Radius of the visible edges (m). Walls and floor meet in the corners of the room and stay sharp.
        static float EdgeRadius(string name)=>name.EndsWith(" wall",StringComparison.Ordinal)||name.EndsWith(" floor",StringComparison.Ordinal)?0:
            name.Contains(" table pedestal")?.018f:name.Contains(" table foot")||name.Contains(" cabinet top")?.014f:name.Contains(" cabinet handle")||name.Contains(" door handle")?.009f:
            name.Contains(" door window")||name.Contains(" stand tray")?.004f:.008f;
        /// <summary>Box with rounded edges and corners: each face is a grid whose outer cells lie on the rounding. Radius 0 gives six flat faces.</summary>
        static void RoundedBox(Bounds b,float radius,out Vector3[] v,out Vector3[] n,out int[] t)
        {
            const int steps=3;int side=radius>0?2*steps+2:2;var half=b.extents;radius=Mathf.Min(radius,.49f*Mathf.Min(half.x,Mathf.Min(half.y,half.z)));
            v=new Vector3[6*side*side];n=new Vector3[v.Length];t=new int[36*(side-1)*(side-1)];int at=0,ti=0;
            // position on the rounding as the tangent of its angle, 0 on the flat part; -1 and 1 = the ridge half way to the next face
            float Slope(int i)=>side==2?0:i<=steps?-Mathf.Tan(Mathf.PI/4*(steps-i)/steps):Mathf.Tan(Mathf.PI/4*(i-steps-1)/steps);
            for(int face=0;face<6;face++)
            {
                int a=face/2,u=(a+1)%3,w=(a+2)%3;float sign=face%2==0?1:-1;int first=at;
                for(int j=0;j<side;j++)for(int i=0;i<side;i++)
                {
                    var d=Vector3.zero;d[a]=sign;d[u]=Slope(i);d[w]=Slope(j);d.Normalize();var p=Vector3.zero;
                    p[a]=sign*(half[a]-radius);p[u]=(i<side/2?-1:1)*(half[u]-radius);p[w]=(j<side/2?-1:1)*(half[w]-radius);n[at]=d;v[at++]=b.center+p+radius*d;
                }
                for(int j=0;j<side-1;j++)for(int i=0;i<side-1;i++)
                {
                    int c=first+j*side+i,right=c+1,up=c+side,far=up+1;
                    if(sign>0){t[ti++]=c;t[ti++]=right;t[ti++]=far;t[ti++]=c;t[ti++]=far;t[ti++]=up;}else{t[ti++]=c;t[ti++]=far;t[ti++]=right;t[ti++]=c;t[ti++]=up;t[ti++]=far;}
                }
            }
        }
        // How worn each kind of surface looks: share of stains, flecks, gloss change, slope; then tiles per metre of stains, flecks across and along.
        Texture2D wear;
        internal static void Detail(Material mat,string picture,float width,float slopeSquare,Vector4 shares)
        {
            var tile=Resources.Load<Texture2D>("CloseDetail/"+picture);if(tile==null)throw new InvalidDataException("Close detail picture missing: "+picture);
            mat.SetTexture("_Detail",tile);mat.SetVector("_DetailSize",new Vector4(width,slopeSquare,0,0));mat.SetVector("_DetailForm",shares);
        }
        // The walls at the head and across from the learner, and the door in the first, face the lamps and take less of their colour (room.side_wall_shade): they were almost white (N150, N737).
        static bool FacesLamps(string name)=>name.Contains(" back ")||name.Contains(" right wall")||name.EndsWith(" right trim",StringComparison.Ordinal)||name.Contains("OR326 door")&&!name.EndsWith(" handle",StringComparison.Ordinal);
        void Wear(Material mat,Part part)
        {
            if(mat.shader.name!="DCL/RoomSurface")return;if(wear==null)wear=Resources.Load<Texture2D>("ExistingScene/Textures/RoomWear");if(wear==null)throw new InvalidDataException("Room wear texture missing");
            string name=part.name;Vector4 mix=new Vector4(.10f,.05f,.20f,.02f),scale=new Vector4(1.6f,3,3,0);
            if(name.EndsWith(" wall",StringComparison.Ordinal)){mix=new Vector4(.09f,.03f,.22f,.05f);scale=new Vector4(.55f,2.2f,2.2f,0);}
            else if(name.EndsWith(" floor",StringComparison.Ordinal)||name.EndsWith(" cove",StringComparison.Ordinal)){mix=new Vector4(.10f,name.EndsWith(" cove",StringComparison.Ordinal)?.22f:.50f,.07f,.02f);scale=new Vector4(.6f,1.9f,1.9f,0);} // the coved foot of the wall is the same vinyl turned up (N411); it faces the eye, where the slanting floor blurs its own flecks, and looked like concrete with as many (N953)
            else if(name.EndsWith(" cloth",StringComparison.Ordinal)||name.EndsWith(" linen",StringComparison.Ordinal)){mix=new Vector4(.09f,.08f,.05f,.22f);scale=new Vector4(1.3f,6,6,0);} // twice as strong, the stains were clouds of watercolour on the cloth of the instrument table (N995)
            else if(name.Contains(" cabinet top")){mix=new Vector4(.03f,.05f,.02f,.005f);scale=new Vector4(1.4f,7,.12f,0);} // even brushed plate; the stains of the fronts looked like wet plaster on it (N353), and so did the clouds of the brushing picture under the lamps (N909, Detail below)
            else if(name.Contains(" cabinet ")||name.Contains(" door ")){mix=new Vector4(.12f,.04f,.30f,.03f);scale=new Vector4(.9f,2.5f,2.5f,0);}
            else if(name.Contains(" chrome")||name.StartsWith("Room ",StringComparison.Ordinal)&&(name.EndsWith(" steel",StringComparison.Ordinal)||name.EndsWith(" instrument",StringComparison.Ordinal)))mix=new Vector4(.06f,0,.06f,0); // drawn tubes are smooth; brushed flecks broke thin poles and handles into dashes (N305)
            else if(name.EndsWith(" aluminium",StringComparison.Ordinal)){mix=new Vector4(.04f,.03f,.04f,.01f);scale=new Vector4(1.4f,7,.12f,0);} // mostly upright rods: the brushing lay across them as blurred bands (N738)
            else if(name.EndsWith(" grey",StringComparison.Ordinal)||name.EndsWith(" dark",StringComparison.Ordinal)||name.EndsWith(" cuff",StringComparison.Ordinal)||name.EndsWith(" dial",StringComparison.Ordinal))mix=new Vector4(.07f,.04f,.012f,.003f); // the seat of the stool looked like soiled leather (N960); painted plate: under a lamp the shelf of the trolley was blotched like wet plaster (N898); moulded sleeves and printed scales: wrinkled like leather from close up (N970)
            else if(part.metallic>.5f){mix=new Vector4(.04f,.10f,.05f,.01f);scale=new Vector4(1.4f,7,.12f,0);} // brushed: the flecks are drawn out along one direction, long and faint; stronger ones looked like scratched glass (N335); along the brushing of PlateDetail, for across it the steel looked like sackcloth (N584)
            // Walls and cabinets are light in the photographs (N240). Colours above 1 already carry the light of the ceiling. By eye.
            float peak=Mathf.Max(part.color[0],Mathf.Max(part.color[1],part.color[2]));bool wall=name.EndsWith(" wall",StringComparison.Ordinal)||name.EndsWith(" grout",StringComparison.Ordinal)||name.Contains(" cabinet ")||name.Contains(" door ")||name.EndsWith(" trim",StringComparison.Ordinal)||name.EndsWith(" front",StringComparison.Ordinal)||name.EndsWith(" carton",StringComparison.Ordinal)||name.EndsWith(" leaf",StringComparison.Ordinal)||name.EndsWith(" pane",StringComparison.Ordinal)||name.EndsWith(" dial",StringComparison.Ordinal)||name.EndsWith(" paper",StringComparison.Ordinal)||name.StartsWith("Room ",StringComparison.Ordinal)&&name.EndsWith(" white",StringComparison.Ordinal);
            mat.SetFloat("_Fill",peak>1?0:name.EndsWith(" floor",StringComparison.Ordinal)||name.EndsWith(" cove",StringComparison.Ordinal)?.9f:name.EndsWith(" granules",StringComparison.Ordinal)||name.EndsWith(" canister",StringComparison.Ordinal)?.9f:FacesLamps(name)||name.Contains(" cabinet body")?1.3f:name.EndsWith(" card",StringComparison.Ordinal)?1.1f:name.EndsWith(" cotton",StringComparison.Ordinal)?1f:wall?.6f:.22f);
            mat.SetTexture("_Wear",wear);mat.SetVector("_WearMix",mix);mat.SetVector("_WearScale",scale);
            // Fine surface from 30-60 cm (tools/close_detail/tiles.py prints the slope squares). Walls, floor, paper, print and what shines by itself stay without. By eye.
            bool tube=name.Contains(" chrome")||name.StartsWith("Room ",StringComparison.Ordinal)&&(name.EndsWith(" steel",StringComparison.Ordinal)||name.EndsWith(" instrument",StringComparison.Ordinal));
            bool plain=peak>1||wall&&!name.EndsWith(" white",StringComparison.Ordinal)||name.EndsWith(" floor",StringComparison.Ordinal)||name.EndsWith(" cove",StringComparison.Ordinal)||name.EndsWith(" mat",StringComparison.Ordinal)||name.EndsWith(" cloth",StringComparison.Ordinal)||name.EndsWith(" linen",StringComparison.Ordinal)||name.EndsWith(" print",StringComparison.Ordinal)||name.EndsWith(" granules",StringComparison.Ordinal)||name.EndsWith(" nitrile",StringComparison.Ordinal)||name.EndsWith(" tubing",StringComparison.Ordinal);
            if(name.EndsWith(" cotton",StringComparison.Ordinal))Detail(mat,"CottonDetail",.048f,.0973f,new Vector4(.5f,.35f,.4f,0)); // the weave of the gauze pads (N815)
            else if(name.EndsWith(" cloth",StringComparison.Ordinal)||name.EndsWith(" linen",StringComparison.Ordinal))Detail(mat,"LinenDetail",.072f,.0448f,new Vector4(.6f,.45f,.5f,0)); // close weave: folded towels and the cloth in the tray looked painted (N840)
            else if(part.metallic>.3f||name.Contains(" cabinet top"))Detail(mat,"PlateDetail",.24f,.0025f,name.EndsWith(" aluminium",StringComparison.Ordinal)?new Vector4(.05f,.12f,.2f,0):name.Contains(" cabinet top")?new Vector4(.125f,.14f,.12f,0):new Vector4(tube?0:.125f,tube?.12f:.45f,tube?.25f:.55f,0));
            else if(!plain)Detail(mat,"PlasticDetail",.09f,.0283f,name.EndsWith(" black",StringComparison.Ordinal)||name.EndsWith(" rubber",StringComparison.Ordinal)||name.EndsWith(" dark",StringComparison.Ordinal)?new Vector4(.06f,.20f,.25f,0):name.EndsWith(" grey",StringComparison.Ordinal)||name.EndsWith(" cuff",StringComparison.Ordinal)||name=="Anaesthesia white"?new Vector4(.05f,.12f,.05f,0):new Vector4(.25f,.35f,.35f,0)); // hoses are smooth: the grain of a housing drew a row of beads where the light ends on them (N768), and painted trays were blotched under a lamp (N948)
        }
        // Lamps, ceiling, wall joints and what stands against the far wall drop no shadow (see the room's shell above); the items on the floor do,
        // except the trolley: its shadow almost met that of the instrument table and left one light chip of floor beside the patient (N242). The contact shade still grounds it.
        static bool FurnishingShadow(string item)=>item=="Room table"||item=="Room set table"||item=="Room bucket"||item=="Room stool";
        void Furnish(Part part,Renderer renderer,SurgeryProfile profile)
        {
            string kind=part.name.Substring(part.name.LastIndexOf(' ')+1);bool clear=kind=="glass"||kind=="film"||kind=="shade",shaded=FacesLamps(part.name)&&kind!="cove";string key=shaded?kind+" shaded":kind;
            if(!furnishingMaterials.TryGetValue(key,out var mat))
            {
                float shade=shaded&&profile!=null?profile.Get("room.side_wall_shade","ratio"):1;mat=new Material(Shader.Find(clear?"DCL/StandardLit":"DCL/RoomSurface")){name=key};Wear(mat,part);
                mat.color=new Color(part.color[0]*shade,part.color[1]*shade,part.color[2]*shade,part.color[3]).gamma;mat.SetFloat("_Glossiness",1-part.roughness);mat.SetFloat("_Metallic",part.metallic);furnishingMaterials[key]=mat;if(kind=="shade")mat.SetTexture("_OcclusionMap",Texture2D.blackTexture); // seen at a slant it threw the room back and lay lighter than the dark floor
            }
            renderer.sharedMaterial=mat;if(clear)AnaesthesiaStation.Glass(renderer);
        }
    }
}
