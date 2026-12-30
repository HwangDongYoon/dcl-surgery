using System;
using System.Linq;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
public static class FinalDeferredNormalChecks
{
    static void CheckProjectedInversion()
    {
        var host=new GameObject("Projected face rollback fixture");var filter=host.AddComponent<MeshFilter>();var source=new Mesh();source.vertices=new[]{new Vector3(-1,0,-1),new Vector3(1,0,-1),new Vector3(0,0,1),new Vector3(0,0,-1),Vector3.zero,new Vector3(0,0,1)};source.triangles=new[]{0,1,2,3,4,5};source.RecalculateBounds();filter.sharedMesh=source;
        try{using(var motion=new TissueOrganMotion(filter,.1f,1,.85f,4,5,.02f,null,true)){
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;var type=typeof(TissueOrganMotion);var solver=type.GetField("solver",flags).GetValue(motion);var solverType=solver.GetType();Vector3[] Snapshot(string name)=>(Vector3[])((Vector3[])solverType.GetField(name,flags).GetValue(solver)).Clone();
            bool allow=true;int checks=0,corrections=0;type.GetProperty("CandidateValidator",flags).SetValue(motion,new Func<Vector3[],bool>(_=>{checks++;return allow;}));
            type.GetProperty("CandidateCorrection",flags).SetValue(motion,new Func<Vector3[],Vector3>(_=>{corrections++;var value=(Vector3)solverType.GetMethod("Position").Invoke(solver,new object[]{0});solverType.GetMethod("Move").Invoke(solver,new object[]{0,value+Vector3.forward*4});return Vector3.right*.001f;}));
            type.GetProperty("CandidateCorrectionAttempts",flags).SetValue(motion,2);type.GetProperty("CandidateParallelChunks",flags).SetValue(motion,8);
            var anchor=source.vertices[0];motion.Grab(anchor,Vector3.right*.1f);motion.Step(.02f,Vector3.zero);allow=false;checks=0;motion.Grab(anchor,Vector3.right*.2f);var before=filter.sharedMesh.vertices;var positions=Snapshot("position");var velocities=Snapshot("velocity");var targets=Snapshot("grabTarget");motion.Step(.02f,Vector3.zero);
            if(checks!=1||corrections!=1||!(bool)type.GetProperty("ContactBlocked",flags).GetValue(motion)||!before.SequenceEqual(filter.sharedMesh.vertices)||!positions.SequenceEqual(Snapshot("position"))||!velocities.SequenceEqual(Snapshot("velocity"))||!targets.SequenceEqual(Snapshot("grabTarget")))throw new Exception("Injected projected face inversion did not roll back");
            allow=true;motion.Grab(anchor,Vector3.right*.05f);motion.Step(.02f,Vector3.zero);if((bool)type.GetProperty("ContactBlocked",flags).GetValue(motion))throw new Exception("Projected inversion retry remained blocked");
        }if(filter.sharedMesh!=source)throw new Exception("Projected inversion source not restored");Debug.Log("DCL_PROJECTED_FACE_ROLLBACK PASS injectedSolverFault=true candidateRechecked=false mesh=true solver=true grabTarget=true blocked=true retry=true synthetic=true gpu=false");}
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(source);}
    }
    public static void Check()
    {
        CheckProjectedInversion();
        var obj=GameObject.CreatePrimitive(PrimitiveType.Sphere);var filter=obj.GetComponent<MeshFilter>();var original=filter.sharedMesh;
        try{using(var motion=new TissueOrganMotion(filter,.1f,1,.85f,4,.1f,.02f,null,true)){
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;var validator=typeof(TissueOrganMotion).GetProperty("CandidateValidator",flags);var blocked=typeof(TissueOrganMotion).GetProperty("ContactBlocked",flags);int calls=0;bool allow=true;
            validator.SetValue(motion,new Func<Vector3[],bool>(_=>{calls++;return allow;}));typeof(TissueOrganMotion).GetProperty("CandidateCorrection",flags).SetValue(motion,new Func<Vector3[],Vector3>(_=>Vector3.left*.001f));typeof(TissueOrganMotion).GetProperty("CandidateCorrectionAttempts",flags).SetValue(motion,2);typeof(TissueOrganMotion).GetProperty("CandidateParallelChunks",flags).SetValue(motion,8);
            var anchor=new Vector3(0,0,original.bounds.min.z);motion.Grab(anchor,Vector3.right*.02f);motion.Step(.02f,Vector3.zero);var safeVertices=filter.sharedMesh.vertices;var safeNormals=filter.sharedMesh.normals;
            calls=0;allow=false;motion.Grab(anchor,Vector3.right*.05f);motion.Step(.02f,Vector3.zero);if(calls!=3||!(bool)blocked.GetValue(motion)||!filter.sharedMesh.vertices.SequenceEqual(safeVertices)||!filter.sharedMesh.normals.SequenceEqual(safeNormals))throw new Exception("Failed contact did not roll back the accepted mesh");
            allow=true;motion.Grab(anchor,Vector3.right*.01f);motion.Step(.02f,Vector3.zero);if((bool)blocked.GetValue(motion))throw new Exception("Contact retry remained blocked");
        }if(filter.sharedMesh!=original)throw new Exception("Original surface not restored");Debug.Log("DCL_FINAL_DEFERRED_NORMAL_TEST PASS rollbackVertices=true rollbackNormals=true retry=true sourceRestored=true synthetic=true gpu=false");}
        finally{UnityEngine.Object.DestroyImmediate(obj);}
    }
}
