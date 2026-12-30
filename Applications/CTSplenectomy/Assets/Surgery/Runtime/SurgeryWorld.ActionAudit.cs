using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // Self-test of ShowAction (#236): after an action was drawn once, a second, equal redraw must change nothing. It compares every
    // object below the scene root: transform, active flag, mesh contents, line points, renderer state and material values, the wound and
    // prep masks, and the camera. Not compared: property blocks and the inner state of the motion solvers. Any difference means the single redraw left something behind that the old double redraw had finished.
    public sealed partial class SurgeryWorld
    {
        internal static bool AuditActionsForTest;internal int ActionsAuditedForTest{get;private set;}internal readonly SortedSet<int> StagesAuditedForTest=new SortedSet<int>();
        // Objects a redraw replaced: Unity removes them at the end of the frame, so until then they are still below the root.
        int focusBeforeAction;internal static readonly HashSet<GameObject> discarded=new HashSet<GameObject>();
        void Discard(GameObject g){if(AuditActionsForTest&&g!=null)discarded.Add(g);Destroy(g);}

        // Self-test at the end of a stitch gesture: clearing it once more with its own redraw, as every release did before, must change nothing either.
        internal int GesturesAuditedForTest{get;private set;}
        internal void AuditGestureForTest(){AuditAction(()=>ClearGesture());GesturesAuditedForTest++;}
        void AuditAction(Action first=null)
        {
            // FollowClosureStitch moves the view only when the next stitch begins and returns early while the stitch is the same, so the view holds
            // within a stitch while the wound closes under it: only after a change of the stitch must it stand where the wound is now.
            if(closureFocusStitch>=0&&ClosureFollows&&(closureFocusStitch!=done.Count||closureFocusStitch!=focusBeforeAction&&closureFocusApplied!=ClosureFocus(done.Count)))throw new InvalidOperationException("The close view follows the wound as it was before stitch "+done.Count+" of stage "+stage);
            var once=SceneState();first?.Invoke();DropFat();UpdateMasks();RenderState();var twice=SceneState();var wrong=new List<string>();
            foreach(var pair in once)if(!twice.TryGetValue(pair.Key,out var other))wrong.Add(pair.Key+" gone");else if(other!=pair.Value)wrong.Add(pair.Key+" "+pair.Value+" / "+other);
            foreach(var key in twice.Keys)if(!once.ContainsKey(key))wrong.Add(key+" new");
            if(wrong.Count>0)throw new InvalidOperationException("A second redraw changed "+wrong.Count+" values after "+(first!=null?"a gesture beside ":"")+"action "+done.Count+" of stage "+stage+":\n"+string.Join("\n",wrong.Take(20)));
            discarded.RemoveWhere(g=>g==null);ActionsAuditedForTest++;StagesAuditedForTest.Add(stage);
        }

        Dictionary<string,string> SceneState()
        {
            var state=new Dictionary<string,string>();var materials=new Dictionary<Material,string>();var meshes=new Dictionary<Mesh,string>();
            string Bits(Vector3 v)=>v.x.ToString("R")+","+v.y.ToString("R")+","+v.z.ToString("R");string Turn(Quaternion q)=>q.x.ToString("R")+","+q.y.ToString("R")+","+q.z.ToString("R")+","+q.w.ToString("R");
            void Visit(Transform t,string path)
            {
                state[path+" transform"]=Bits(t.localPosition)+" "+Turn(t.localRotation)+" "+Bits(t.localScale)+" active="+t.gameObject.activeSelf;
                var filter=t.GetComponent<MeshFilter>();if(filter!=null&&filter.sharedMesh!=null)state[path+" mesh"]=MeshState(filter.sharedMesh,meshes);
                var renderer=t.GetComponent<Renderer>();
                if(renderer is LineRenderer line){var at=new Vector3[line.positionCount];line.GetPositions(at);state[path+" line"]=line.startWidth.ToString("R")+" "+line.endWidth.ToString("R")+" "+line.loop+" "+line.useWorldSpace+" "+string.Join(" ",at.Select(Bits));}
                if(renderer!=null)
                {
                    state[path+" renderer"]=renderer.enabled+" "+renderer.shadowCastingMode+" "+renderer.receiveShadows;var shared=renderer.sharedMaterials;
                    for(int i=0;i<shared.Length;i++)state[path+" material "+i]=shared[i]==null?"none":MaterialState(shared[i],materials);
                }
                var seen=new Dictionary<string,int>();
                foreach(Transform child in t){if(discarded.Contains(child.gameObject))continue;seen.TryGetValue(child.name,out int same);seen[child.name]=same+1;Visit(child,path+"/"+child.name+"#"+same);}
            }
            Visit(transform,name);
            foreach(var mask in new[]{("incision",incisionMask),("prep",prepMask),("closure",closureMask),("moved wound",movedWoundMask)})if(mask.Item2!=null)state["mask "+mask.Item1]=Hash128.Compute(mask.Item2.GetRawTextureData<byte>())+" "+mask.Item2.filterMode;
            if(cameraView!=null)state["camera"]=Bits(cameraView.transform.position)+" "+Turn(cameraView.transform.rotation)+" "+cameraView.fieldOfView.ToString("R")+" "+cameraView.lensShift.x.ToString("R")+","+cameraView.lensShift.y.ToString("R")+" "+cameraView.usePhysicalProperties;
            state["view follow"]=Bits(focus)+" "+Bits(closureFocusShift)+" "+Bits(closureFocusApplied)+" "+closureFocusStitch+" "+hilarFocusBranch;state["spleen"]=spleenRising+" "+spleenSettling+" "+spleenPoseReturning+" "+supportSagPrepared;
            return state;
        }

        static string MeshState(Mesh mesh,Dictionary<Mesh,string> known)
        {
            if(known.TryGetValue(mesh,out var text))return text;
            var hash=new Hash128();
            if(mesh.isReadable)using(var all=Mesh.AcquireReadOnlyMeshData(mesh))
            {
                var data=all[0];for(int i=0;i<data.vertexBufferCount;i++){var part=Hash128.Compute(data.GetVertexData<byte>(i));HashUtilities.AppendHash(ref part,ref hash);}
                var indices=Hash128.Compute(data.GetIndexData<byte>());HashUtilities.AppendHash(ref indices,ref hash);
            }
            else hash=Hash128.Compute(mesh.GetEntityId().ToString());
            return known[mesh]=mesh.vertexCount+" "+hash+" "+mesh.bounds.ToString("R");
        }

        static string MaterialState(Material material,Dictionary<Material,string> known)
        {
            if(known.TryGetValue(material,out var text))return text;
            var shader=material.shader;var parts=new List<string>{material.name,shader.name,material.renderQueue.ToString(),string.Join(",",material.shaderKeywords)};
            for(int i=0;i<shader.GetPropertyCount();i++)
            {
                int id=shader.GetPropertyNameId(i);string value;
                switch(shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Texture:var texture=material.GetTexture(id);value=texture==null?"none":texture.name+" "+texture.GetEntityId();break;
                    case ShaderPropertyType.Color:case ShaderPropertyType.Vector:value=material.GetVector(id).ToString("R");break;
                    case ShaderPropertyType.Int:value=material.GetInteger(id).ToString();break;
                    default:value=material.GetFloat(id).ToString("R");break;
                }
                parts.Add(shader.GetPropertyName(i)+"="+value);
            }
            return known[material]=string.Join(" ",parts);
        }
    }
}
