using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace DCL.Surgery
{
    // Runtime pose of the V59 stand-in. Captures the verified pristine rest once, then poses or restores the shared body meshes in place.
    // Fur roots get a per-root rotation through PatientFibreMotion; translation already follows the posed skin through its anchors.
    // The rig file holds the four paw-tip geodesic distance fields over the welded source surface (built by V59PoseRig in the Editor).
    public sealed class PatientPose : MonoBehaviour
    {
        public TextAsset rig;
        MeshFilter[] filters;Vector3[][] restVertices,restNormals;Vector4[][] restTangents;Bounds[] restBounds;
        // Exterior meshes outside the welded skin surface (airway tube and circuit, tie bandage, ocular surface): rigid, they follow the head turn.
        MeshFilter[] accessories;Vector3[][] accessoryVertices,accessoryNormals;Vector4[][] accessoryTangents;Bounds[] accessoryBounds;
        LimbPoseSolver.Surface surface;float[][] distance;Quaternion[] frame;LimbPoseSolver.Result posed;
        public string Current {get;private set;}="rest";
        public LimbPoseSolver.Tie[] Ties {get;private set;}=Array.Empty<LimbPoseSolver.Tie>();
        public Vector3[] RestVertices(int part)=>restVertices[part];
        public bool Captured=>surface!=null;
        static string Hash(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
        public void Capture()
        {
            if(surface!=null)return;
            if(rig==null)throw new InvalidDataException("Patient pose rig missing");
            var bridge=GetComponent<PatientVisualBridge>();filters=bridge.SurfaceFilters().ToArray();
            // Their generated mesh assets are all named "Fur", which SurfaceFilters skips, so find them by the Accessories group under the exterior.
            var group=bridge.fur?bridge.fur.transform.Find("Accessories"):null;
            accessories=group?group.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.sharedMesh!=null&&Array.IndexOf(filters,f)<0).ToArray():Array.Empty<MeshFilter>();
            foreach(var f in accessories){var copy=Instantiate(f.sharedMesh);copy.name=f.sharedMesh.name;f.sharedMesh=copy;}
            accessoryVertices=accessories.Select(f=>f.sharedMesh.vertices).ToArray();accessoryNormals=accessories.Select(f=>f.sharedMesh.normals).ToArray();accessoryTangents=accessories.Select(f=>f.sharedMesh.tangents).ToArray();accessoryBounds=accessories.Select(f=>f.sharedMesh.bounds).ToArray();
            var ids=GetComponent<SkinSourceMapping>().Resolve(filters);
            // Pose edits private copies, never the imported mesh assets (editor tools must not be able to save a posed rest).
            foreach(var f in filters){var copy=Instantiate(f.sharedMesh);copy.name=f.sharedMesh.name;f.sharedMesh=copy;}
            restVertices=filters.Select(f=>f.sharedMesh.vertices).ToArray();restNormals=filters.Select(f=>f.sharedMesh.normals).ToArray();restTangents=filters.Select(f=>f.sharedMesh.tangents).ToArray();restBounds=filters.Select(f=>f.sharedMesh.bounds).ToArray();
            surface=LimbPoseSolver.Weld(restVertices,filters.Select(f=>f.sharedMesh.triangles).ToArray(),ids);
            using var reader=new BinaryReader(new MemoryStream(rig.bytes));
            if(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))!="DCL59PR1")throw new InvalidDataException("Invalid patient pose rig signature");
            string manifest=reader.ReadString();if(manifest!=GetComponent<SkinSourceMapping>().manifestSha256)throw new InvalidDataException("Patient pose rig was built for another source manifest");
            int count=reader.ReadInt32(),limbs=reader.ReadInt32();if(count!=surface.points.Length||limbs!=4)throw new InvalidDataException("Patient pose rig does not match the welded surface");
            distance=new float[4][];for(int k=0;k<4;k++){distance[k]=new float[count];for(int i=0;i<count;i++)distance[k][i]=reader.ReadSingle();}
        }
        // preset==null restores the pristine rest bit-exactly.
        public LimbPoseSolver.Result Apply(LimbPosePreset preset)
        {
            Capture();
            var result=LimbPoseSolver.SolveCached(surface,distance,preset);
            for(int p=0;p<filters.Length;p++)
            {
                var mesh=filters[p].sharedMesh;var ids=surface.partIds[p];
                if(preset==null){mesh.vertices=restVertices[p];if(restNormals[p].Length>0)mesh.normals=restNormals[p];if(restTangents[p].Length>0)mesh.tangents=restTangents[p];mesh.bounds=restBounds[p];continue;}
                var v=(Vector3[])restVertices[p].Clone();var n=(Vector3[])restNormals[p].Clone();var t=(Vector4[])restTangents[p].Clone();
                for(int i=0;i<v.Length;i++){int g=ids[i];var r=result.frame[g];v[i]=result.moved[g];if(n.Length>0)n[i]=r*n[i];if(t.Length>0){var d=r*(Vector3)t[i];t[i]=new Vector4(d.x,d.y,d.z,t[i].w);}}
                mesh.vertices=v;if(n.Length>0)mesh.normals=n;if(t.Length>0)mesh.tangents=t;mesh.RecalculateBounds();
            }
            // Accessories whose rest centre lies cranial of the fixed-head boundary turn with the head. The airway parts turn rigidly; cranial of the
            // circuit anchor (the Y-piece) the corrugated limbs (parts longer than the outer radius) bend back to their rest course with distance from it, so the far circuit keeps its
            // route off the table instead of swinging down under the drape.
            int turned=0;float lowest=float.PositiveInfinity;
            for(int p=0;p<accessories.Length;p++)
            {
                var mesh=accessories[p].sharedMesh;bool turn=preset!=null&&accessoryBounds[p].center.z>result.headCaudal;
                if(!turn){mesh.vertices=accessoryVertices[p];if(accessoryNormals[p].Length>0)mesh.normals=accessoryNormals[p];if(accessoryTangents[p].Length>0)mesh.tangents=accessoryTangents[p];mesh.bounds=accessoryBounds[p];continue;}
                var h=result.preset;if(!(h.circuitOuter>h.circuitInner))throw new InvalidDataException("Circuit follow radii out of order");
                // Only the long circuit limbs bend; short parts hanging off the tube (pilot balloon, inflation line) stay rigid with it.
                var size=accessoryBounds[p].size;bool bends=Mathf.Max(size.x,Mathf.Max(size.y,size.z))>h.circuitOuter;var v=(Vector3[])accessoryVertices[p].Clone();var n=(Vector3[])accessoryNormals[p].Clone();var t=(Vector4[])accessoryTangents[p].Clone();
                for(int i=0;i<v.Length;i++)
                {
                    float share=1;if(bends&&v[i].z>h.circuitAnchor.z){float x=Mathf.Clamp01(((v[i]-h.circuitAnchor).magnitude-h.circuitInner)/(h.circuitOuter-h.circuitInner));share=1-x*x*(3-2*x);}
                    var q=Quaternion.AngleAxis(h.headExtension*share,Vector3.right);v[i]=result.headPivot+q*(v[i]-result.headPivot);lowest=Mathf.Min(lowest,v[i].y-result.dorsum);
                    if(i<n.Length)n[i]=q*n[i];if(i<t.Length){var d=q*(Vector3)t[i];t[i]=new Vector4(d.x,d.y,d.z,t[i].w);}
                }
                mesh.vertices=v;if(n.Length>0)mesh.normals=n;if(t.Length>0)mesh.tangents=t;mesh.RecalculateBounds();turned++;
            }
            if(preset!=null)result.report.Add($"DCL_POSE_ACCESSORIES {preset.name} parts={accessories.Length} turned={turned} lowestAboveDorsum={lowest:F4}");
            frame=result.frame;posed=preset==null?null:result;PushRootRotations();
            Ties=result.ties;Current=preset==null?"rest":preset.name;
            foreach(var line in result.report)Debug.Log(line);
            return result;
        }
        // Ventral trunk rounding on the current meshes (after the V59 patch recess): every copy of a welded point scales its own height towards
        // the dorsum by that point's ratio, so the recess lift and the seam stay as they are; normals, tangents and fur root frames turn with
        // the welded area normal.
        public void RoundTrunk(LimbPosePreset preset)
        {
            if(posed==null)throw new InvalidOperationException("Trunk rounding needs a posed patient");
            var (ratio,turn)=LimbPoseSolver.RoundTrunk(surface,posed,preset);float d=posed.dorsum;
            for(int p=0;p<filters.Length;p++)
            {
                var mesh=filters[p].sharedMesh;var ids=surface.partIds[p];var v=mesh.vertices;var n=mesh.normals;var t=mesh.tangents;bool changed=false;
                for(int i=0;i<v.Length;i++)
                {
                    int g=ids[i];if(ratio[g]>=1)continue;changed=true;v[i].y=d+(v[i].y-d)*ratio[g];var r=turn[g];
                    if(i<n.Length)n[i]=r*n[i];if(i<t.Length){var e=r*(Vector3)t[i];t[i]=new Vector4(e.x,e.y,e.z,t[i].w);}
                }
                if(changed){mesh.vertices=v;if(n.Length>0)mesh.normals=n;if(t.Length>0)mesh.tangents=t;mesh.RecalculateBounds();}
            }
            for(int g=0;g<frame.Length;g++)if(ratio[g]<1)frame[g]=turn[g]*frame[g];
            PushRootRotations();
        }
        // Called after Apply and again once the fur motion initializes, whichever comes last.
        public void PushRootRotations()
        {
            var motion=GetComponent<PatientFibreMotion>();if(frame==null||motion==null||motion.RootCount==0)return;
            var rotation=new Quaternion[motion.RootCount];for(int i=0;i<rotation.Length;i++){var (part,vertex)=motion.DominantVertex(i);rotation[i]=frame[surface.partIds[part][vertex]];}
            motion.SetRootRotations(rotation);
        }
        // Bit-exact restore check for the self-test: every part hashes back to its captured rest.
        void OnDestroy(){if(surface==null)return;foreach(var f in filters.Concat(accessories))if(f!=null&&f.sharedMesh!=null){if(Application.isPlaying)Destroy(f.sharedMesh);else DestroyImmediate(f.sharedMesh);}}
        public bool RestMatches()=>filters.Select((f,p)=>Hash(Bytes(f.sharedMesh.vertices))==Hash(Bytes(restVertices[p]))).All(x=>x)&&accessories.Select((f,p)=>Hash(Bytes(f.sharedMesh.vertices))==Hash(Bytes(accessoryVertices[p]))).All(x=>x);
        static byte[] Bytes(Vector3[] v){var b=new byte[v.Length*12];Buffer.BlockCopy(v.SelectMany(x=>new[]{x.x,x.y,x.z}).ToArray(),0,b,0,b.Length);return b;}
    }
}
