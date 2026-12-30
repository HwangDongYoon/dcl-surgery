using System;
using System.Collections.Generic;
using DCL.Surgery;
using UnityEngine;
// v2 fail-safe regression. Synthetic geometry only; no patient, CT label or clinical material is used.
public static class SpleenNeighbourContactRegression
{
    static Mesh Cube(float half)
    {
        var mesh=new Mesh();
        mesh.vertices=new[]{new Vector3(-half,-half,-half),new Vector3(half,-half,-half),new Vector3(half,half,-half),new Vector3(-half,half,-half),new Vector3(-half,-half,half),new Vector3(half,-half,half),new Vector3(half,half,half),new Vector3(-half,half,half)};
        mesh.triangles=new[]{0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,7,6,3,6,2,0,4,7,0,7,3,1,2,6,1,6,5};mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }
    public static void Check()
    {
        const float tolerance=1e-4f;var neighbour=new GameObject("synthetic neighbour fixture");var capsule=new GameObject("synthetic capsule fixture");var meshes=new List<Mesh>();
        try
        {
            var cube=Cube(.5f);meshes.Add(cube);var filter=neighbour.AddComponent<MeshFilter>();filter.sharedMesh=cube;
            var distance=new SignedMeshDistance(cube.vertices,cube.triangles,tolerance);
            var surfaces=new[]{new SpleenNeighbourContact.Surface("fixture",filter,cube,filter.transform.localToWorldMatrix,distance)};
            var rest=new[]{new Vector3(1f,.11f,.07f),new Vector3(.9f,-.13f,.21f),new Vector3(.3f,.17f,.09f)};
            var none=new List<Bounds>();
            SpleenNeighbourContact Make(IReadOnlyList<Vector3> current,IList<Bounds> boxes)=>SpleenNeighbourContact.Create(rest,Matrix4x4.identity,surfaces,boxes,tolerance,new List<string>(),current,Matrix4x4.identity);
            var contact=Make(rest,none);
            if(contact.SurfaceCount!=1||contact.Floored)throw new Exception("Closed fixture neighbour excluded or falsely floored");
            bool Accepts(SpleenNeighbourContact c,params Vector3[] points)=>c.Accepts(new List<Vector3>(points),Matrix4x4.identity);
            if(!Accepts(contact,rest))throw new Exception("Rest witnesses rejected");
            if(Accepts(contact,new Vector3(.4f,.11f,.07f),rest[1],rest[2]))throw new Exception("New penetration accepted");
            if(Accepts(contact,rest[0],rest[1],new Vector3(.1f,.17f,.09f)))throw new Exception("Deeper baseline penetration accepted");
            if(!Accepts(contact,rest[0],rest[1],new Vector3(.45f,.17f,.09f)))throw new Exception("Penetration reduction rejected");
            if(Accepts(contact,new Vector3(float.NaN,0,0),rest[1],rest[2]))throw new Exception("Nonfinite witness accepted");
            if(Accepts(contact,rest[0],rest[1]))throw new Exception("Witness count change accepted");

            // Rebind from an already deeper shape: that depth is kept (no snap to rest) but may not grow.
            var deeper=new[]{new Vector3(.45f,.11f,.07f),rest[1],rest[2]};var floored=Make(deeper,none);
            if(!floored.Floored||!Accepts(floored,deeper))throw new Exception("Floored rebind rejected the current shape");
            if(Accepts(floored,new Vector3(.35f,.11f,.07f),rest[1],rest[2]))throw new Exception("Floored rebind allowed deeper penetration");
            if(!Accepts(floored,rest))throw new Exception("Floored rebind rejected moving out");

            // Unchecked neighbours are kept as forbidden boxes, never ignored.
            var box=new Bounds(new Vector3(2,0,0),Vector3.one*.4f);var boxed=Make(rest,new[]{box});
            if(boxed.ForbiddenCount!=1||!Accepts(boxed,rest))throw new Exception("Forbidden box changed the clear rest result");
            if(Accepts(boxed,new Vector3(1.9f,0,0),rest[1],rest[2]))throw new Exception("Shape reaching an unchecked neighbour box accepted");
            if(!boxed.Intersects(new Bounds(new Vector3(2,0,0),Vector3.one*.1f))||boxed.Intersects(new Bounds(new Vector3(5,5,5),Vector3.one*.1f)))throw new Exception("Neighbour box test wrong");
            bool nonfinite=false;try{Make(rest,new[]{new Bounds(new Vector3(float.NaN,0,0),Vector3.one)});}catch(ArgumentException){nonfinite=true;}
            if(!nonfinite)throw new Exception("Nonfinite unchecked box accepted");

            // Source changes: swap, transform and an in-place edit that moves the bounds.
            if(!contact.SourcesMatch())throw new Exception("Unchanged neighbour reported changed");
            var swapped=Cube(.5f);meshes.Add(swapped);filter.sharedMesh=swapped;if(contact.SourcesMatch())throw new Exception("Neighbour mesh swap not detected");filter.sharedMesh=cube;
            neighbour.transform.position=new Vector3(0,.001f,0);if(contact.SourcesMatch())throw new Exception("Neighbour transform change not detected");neighbour.transform.position=Vector3.zero;
            var original=cube.vertices;var edited=(Vector3[])original.Clone();edited[6]+=new Vector3(.01f,0,0);cube.vertices=edited;cube.RecalculateBounds();
            if(contact.SourcesMatch())throw new Exception("In-place neighbour edit not detected");cube.vertices=original;cube.RecalculateBounds();
            if(!contact.SourcesMatch())throw new Exception("Restored neighbour reported changed");
            var open=new Mesh();meshes.Add(open);open.vertices=new[]{Vector3.zero,Vector3.right,Vector3.up};open.triangles=new[]{0,1,2};bool openRejected=false;try{new SignedMeshDistance(open.vertices,open.triangles,tolerance);}catch(ArgumentException){openRejected=true;}
            if(!openRejected)throw new Exception("Open neighbour accepted as signed surface");

            // Released recovery: a partial step toward rest is staged without touching the visible mesh until committed.
            var body=Cube(.05f);meshes.Add(body);var capsuleFilter=capsule.AddComponent<MeshFilter>();capsuleFilter.sharedMesh=body;
            var motion=new TissueOrganMotion(capsuleFilter,.1f,1,.85f,3,.02f,.02f,null,true,true,null,true);
            try
            {
                var buffer=new TissueOrganMotion.BufferedCandidate(motion);
                motion.Grab(new Vector3(0,0,.05f),new Vector3(.004f,0,0));for(int i=0;i<5;i++)motion.Step(.02f,Physics.gravity);motion.Release();motion.Step(.02f,Physics.gravity);
                var held=new List<Vector3>();capsuleFilter.sharedMesh.GetVertices(held);float before=motion.MaximumOffset;
                buffer.Capture();if(!buffer.PrepareRestRecovery(.02f,.5f))throw new Exception("Partial recovery not staged");
                var visible=new List<Vector3>();capsuleFilter.sharedMesh.GetVertices(visible);for(int i=0;i<held.Count;i++)if(!visible[i].Equals(held[i]))throw new Exception("Staged recovery changed the visible mesh");
                buffer.Commit();var after=new List<Vector3>();capsuleFilter.sharedMesh.GetVertices(after);bool moved=false;for(int i=0;i<held.Count;i++)moved|=!after[i].Equals(held[i]);
                if(!moved||!(motion.MaximumOffset<before))throw new Exception("Committed partial recovery did not move toward rest");
                buffer.Capture();motion.Step(.02f,Physics.gravity);buffer.Restore();var restored=new List<Vector3>();capsuleFilter.sharedMesh.GetVertices(restored);
                for(int i=0;i<after.Count;i++)if(!restored[i].Equals(after[i]))throw new Exception("Restore did not keep the last accepted shape");
            }
            finally{motion.Dispose();}
            Debug.Log("DCL_SPLEEN_NEIGHBOUR_CONTACT_REGRESSION PASS version=v2 newPenetrationRejected=true deeperRejected=true flooredRebind=true forbiddenBox=true inPlaceEditDetected=true partialRecovery=true restoreHolds=true synthetic=true clinical=false continuous=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(neighbour);UnityEngine.Object.DestroyImmediate(capsule);foreach(var mesh in meshes)UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
