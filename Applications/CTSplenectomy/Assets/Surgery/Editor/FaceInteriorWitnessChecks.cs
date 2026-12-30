using System;
using System.IO;
using DCL.Surgery;
using UnityEngine;
public static class FaceInteriorWitnessChecks
{
    static void Need(bool value,string label){if(!value)throw new Exception(label);}
    static readonly Vector3[] Tetra={Vector3.zero,Vector3.right,Vector3.up,Vector3.forward};
    static readonly int[] TetraFaces={0,2,1,0,1,3,0,3,2,1,2,3};
    static (Vector3[] vertices,int[] indices) ReadCT(string name)
    {var source=Resources.Load<TextAsset>("CT/"+name);if(source==null)throw new Exception("CT mesh missing");using(var reader=new BinaryReader(new MemoryStream(source.bytes))){int nv=reader.ReadInt32(),ni=reader.ReadInt32();var v=new Vector3[nv];var t=new int[ni];for(int i=0;i<nv;i++)v[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());for(int i=0;i<ni;i++)t[i]=reader.ReadInt32();return(v,t);}}
    public static void Check()
    {
        float e=.000001f;var surface=new SignedMeshDistance(Tetra,TetraFaces,e);int[] face={0,1,2};
        var host=new GameObject("Same-object contact source fixture");var filter=host.AddComponent<MeshFilter>();var mesh=new Mesh();filter.sharedMesh=mesh;mesh.vertices=Tetra;mesh.triangles=TetraFaces;
        try
        {
            Need(surface.MatchesReference(mesh.vertices,mesh.triangles),"original source mismatch");var changed=mesh.vertices;changed[0]+=Vector3.left*.01f;mesh.vertices=changed;
            Need(ReferenceEquals(filter.sharedMesh,mesh)&&!surface.MatchesReference(mesh.vertices,mesh.triangles),"in-place source edit was missed");mesh.vertices=Tetra;
            var changedFaces=mesh.triangles;var swap=changedFaces[0];changedFaces[0]=changedFaces[1];changedFaces[1]=swap;mesh.triangles=changedFaces;
            Need(!surface.MatchesReference(mesh.vertices,mesh.triangles),"in-place topology edit was missed");mesh.triangles=TetraFaces;
            surface.UpdateVertices(Array.ConvertAll(Tetra,p=>p+Vector3.right*.01f));Need(surface.MatchesReference(mesh.vertices,mesh.triangles),"dynamic refit changed original source snapshot");surface.UpdateVertices(Tetra);
            Debug.Log("DCL_CONTACT_SOURCE_REFERENCE PASS sameObjectVertexEdit=true topologyEdit=true restoration=true refitPreservesReference=true synthetic=true activeMeshMutationUnchecked=true gpu=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(mesh);}
        var before=new[]{new Vector3(-.2f,.1f,.1f),new Vector3(-.2f,.3f,.1f),new Vector3(-.2f,.1f,.3f)};
        var crossing=new[]{new Vector3(-.1f,.1f,.1f),new Vector3(1.5f,.1f,.1f),new Vector3(1.5f,.2f,.1f)};
        var vertexOnly=new SampledOrganContact(surface,Tetra,before,3,e,4,8,3);var witness=new FaceInteriorWitnessProbe(surface,before,face,4,e);
        foreach(var point in crossing)Need(surface.TryDistance(point,out float d)&&d>0,"crossing vertex not outside");
        var centre=(crossing[0]+crossing[1]+crossing[2])/3;Need(surface.TryDistance(centre,out float cd)&&cd>0,"crossing centroid not outside");
        Need(vertexOnly.CheckStomach(crossing)&&!witness.Accepts(crossing),"interior witness did not improve centroid counterexample");
        var movedSurface=Array.ConvertAll(Tetra,p=>p+Vector3.left*.3f);surface.UpdateVertices(movedSurface);
        Need(!witness.Accepts(before),"moving liver intrusion missed by face witnesses");surface.UpdateVertices(Tetra);Need(witness.Accepts(before),"restoring liver changed face baseline");
        var interior=new[]{new Vector3(.01f,.1f,.1f),new Vector3(.01f,.3f,.1f),new Vector3(.01f,.1f,.3f)};var overlap=new FaceInteriorWitnessProbe(surface,interior,face,4,e);
        Need(overlap.Accepts(interior),"original overlap rejected");var deeper=Array.ConvertAll(interior,p=>p+Vector3.right*.05f);Need(!overlap.Accepts(deeper),"worsened witness accepted");
        var cube=new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(1,1,0),new Vector3(0,1,0),new Vector3(0,0,1),new Vector3(1,0,1),new Vector3(1,1,1),new Vector3(0,1,1)};
        var cubeFaces=new[]{0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,1,2,6,1,6,5,2,3,7,2,7,6,3,0,4,3,4,7};var cubeSurface=new SignedMeshDistance(cube,cubeFaces,e);
        var onSurface=new[]{new Vector3(.70f,.20f,0),new Vector3(.80f,.20f,0),new Vector3(.70f,.30f,0)};var sliding=new FaceInteriorWitnessProbe(cubeSurface,onSurface,face,4,e);
        Need(sliding.Accepts(Array.ConvertAll(onSurface,p=>p+new Vector3(-.5f,.5f,0))),"surface sliding blocked");
        var wideBefore=new[]{new Vector3(-1,.123f,.137f),new Vector3(-1,.323f,.137f),new Vector3(-1,.123f,.337f)};var wideAfter=new[]{wideBefore[0],new Vector3(10,.123f,.137f),new Vector3(10,10,.137f)};
        var sparse=new FaceInteriorWitnessProbe(surface,wideBefore,face,4,e);var hidden=wideAfter[0]*.9f+wideAfter[1]*.095f+wideAfter[2]*.005f;
        Need(surface.TryDistance(hidden,out float hd)&&hd<0&&sparse.Accepts(wideAfter),"unsampled interior counterexample not exhibited");
        var jumpBefore=new[]{new Vector3(-1,.1f,.1f),new Vector3(-1,.3f,.1f),new Vector3(-1,.1f,.3f)};var jump=new FaceInteriorWitnessProbe(surface,jumpBefore,face,4,e);
        Need(jump.Accepts(Array.ConvertAll(jumpBefore,p=>p+Vector3.right*3))&&!jump.Accepts(Array.ConvertAll(jumpBefore,p=>p+Vector3.right*1.5f)),"between-frame counterexample not exhibited");
        var jumpEnd=Array.ConvertAll(jumpBefore,p=>p+Vector3.right*3);
        Need(jump.Accepts(jumpEnd)&&!jump.AcceptsMidpoint(jumpBefore,jumpEnd),"midpoint did not detect the exhibited crossing");
        var farEnd=Array.ConvertAll(jumpBefore,p=>p+Vector3.right*11);
        Need(jump.Accepts(farEnd)&&jump.AcceptsMidpoint(jumpBefore,farEnd)&&!jump.Accepts(Array.ConvertAll(jumpBefore,p=>p+Vector3.right*1.2f)),"between-midpoint crossing counterexample not exhibited");
        Need(!jump.AcceptsMidpoint(null,farEnd)&&jump.Accepts(jumpBefore),"invalid midpoint corrupted baseline");
        Debug.Log("DCL_FACE_MIDPOINT_PROBE PASS detectedExample=true betweenSamplesStillAccepted=true invalidBaselinePreserved=true staticLiverOnly=true synthetic=true wholeSurface=false continuous=false gpu=false");
        var bad=(Vector3[])before.Clone();bad[1]=new Vector3(float.NaN,0,0);Need(!witness.Accepts(bad)&&witness.Accepts(before),"invalid input contaminated baseline");
        var degenerate=(Vector3[])before.Clone();degenerate[1]=degenerate[0];Need(!witness.Accepts(degenerate)&&witness.Accepts(before),"degenerate candidate accepted or contaminated baseline");
        var integration=new SampledOrganContact(new SignedMeshDistance(Tetra,TetraFaces,e),Tetra,before,3,e,4,8,3);
        Need(integration.IncludeStomachFace(face,before),"face selection rejected baseline");
        Need(!integration.CheckStomach(crossing)&&integration.CheckStomach(before),"integrated face missed crossing or damaged accepted state");
        var farLiver=Array.ConvertAll(Tetra,p=>p+Vector3.left*2);var liverIntegration=new SampledOrganContact(new SignedMeshDistance(farLiver,TetraFaces,e),farLiver,crossing,3,e,4,8,3);
        Need(liverIntegration.IncludeStomachFace(face,crossing)&&!liverIntegration.CheckLiver(Tetra),"integrated face missed moving liver");
        Need(liverIntegration.SuggestLiverCorrection(Tetra)==Vector3.zero&&liverIntegration.CheckStomach(crossing)&&liverIntegration.CheckLiver(farLiver),"face rejection did not restore surface");
        var badFace=new[]{0,0,2};bool invalidFace=false;try{integration.IncludeStomachFace(badFace,before);}catch(ArgumentException){invalidFace=true;}
        Need(invalidFace&&!integration.CheckStomach(crossing)&&integration.CheckStomach(before),"failed reselection damaged previous face");
        var simultaneous=new SampledOrganContact(new SignedMeshDistance(Tetra,TetraFaces,e),Tetra,before,3,e,4,8,4);
        var liverAway=Array.ConvertAll(Tetra,p=>p+Vector3.right*.1f);var stomachFollowing=Array.ConvertAll(before,p=>p+Vector3.right*.25f);
        Need(simultaneous.IncludeStomachFace(face,before),"sequential fixture face selection failed");
        Need(!simultaneous.CheckStomach(stomachFollowing),"stomach crossed unmoved liver");
        Need(simultaneous.CheckLiver(liverAway)&&simultaneous.CheckStomach(stomachFollowing),"stomach could not follow a retreated liver");
        Need(!simultaneous.CheckLiver(Tetra),"returning liver penetrated accepted stomach");
        simultaneous.SuggestLiverCorrection(Tetra);Need(simultaneous.CheckStomach(stomachFollowing),"liver rejection failed to restore accepted surface");
        Need(simultaneous.CheckStomach(before)&&simultaneous.CheckLiver(Tetra)&&simultaneous.CheckStomach(before),"sequential release did not restore original state");
        Debug.Log("DCL_CONTACT_SEQUENCE_SELF_TEST PASS firstOrganChecked=true followingAllowed=true returningLiverBlocked=true rejectionPreserved=true sequentialRestore=true synthetic=true continuous=false gpu=false");
        var initialOverlap=new SampledOrganContact(new SignedMeshDistance(Tetra,TetraFaces,e),Tetra,interior,3,e,4,8,3);
        var retreat=Array.ConvertAll(Tetra,p=>p+Vector3.right*.03f);
        Need(initialOverlap.CheckLiver(retreat)&&initialOverlap.IncludeStomachFace(face,interior)&&initialOverlap.CheckLiver(Tetra),"selection changed original face baseline");
        var twoFaces=new[]{before[0],before[1],before[2],new Vector3(-.4f,.1f,.1f),new Vector3(-.4f,.3f,.1f),new Vector3(-.4f,.1f,.3f)};
        var switching=new SampledOrganContact(new SignedMeshDistance(Tetra,TetraFaces,e),Tetra,twoFaces,2,e,4,8,3);
        Need(switching.IncludeStomachFace(face,twoFaces)&&switching.IncludeStomachFace(new[]{3,4,5},twoFaces),"face reselection failed");
        var oldFaceCrossing=(Vector3[])twoFaces.Clone();Array.Copy(crossing,oldFaceCrossing,3);
        Need(switching.CheckStomach(oldFaceCrossing),"old face witnesses accumulated after reselection");
        Debug.Log("DCL_FACE_INTEGRATION PASS faceCrossingRejected=true movingLiverRejected=true restore=true failedReselectionPreserved=true originalBaseline=true oldFaceReplaced=true synthetic=true wholeSurface=false continuous=false gpu=false");
        Debug.Log("DCL_FACE_INTERIOR_WITNESS_PROBE PASS witnesses="+witness.WitnessCount+" centroidOutsideCrossingRejected=true movingSurfaceRejected=true surfaceRestore=true baselineOverlapPreserved=true worsenedSampleRejected=true surfaceSliding=true invalidUnchanged=true degenerateRejected=true unsampledInteriorStillAccepted=true jumpEndpointsStillAccepted=true synthetic=true wholeSurface=false continuous=false gpu=false");
    }
    public static void CheckCT()
    {
        var stomach=ReadCT("stomach");var liver=ReadCT("liver");var reference=new SignedMeshDistance(liver.vertices,liver.indices,.000001f);FaceInteriorWitnessProbe witness=null;int chosen=-1;
        var comparison=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<100;i++)Need(reference.MatchesReference(liver.vertices,liver.indices),"unchanged CT source mismatch");
        Debug.Log("DCL_CONTACT_REFERENCE_COMPARE_COST vertices="+liver.vertices.Length+" indices="+liver.indices.Length+" meanMs="+(comparison.Elapsed.TotalMilliseconds/100).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" arraysOnly=true unityReadbackExcluded=true syntheticMutation=false gpu=false");
        for(int i=0;i<Math.Min(stomach.indices.Length,3000);i+=3)try{witness=new FaceInteriorWitnessProbe(reference,stomach.vertices,new[]{stomach.indices[i],stomach.indices[i+1],stomach.indices[i+2]},4,.000001f);chosen=i/3;break;}catch(ArgumentException){}
        Need(witness!=null,"no known CT baseline face in search window");var watch=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<100;i++)Need(witness.Accepts(stomach.vertices),"CT baseline face changed");
        Debug.Log("DCL_CT_FACE_WITNESS_COST face="+chosen+" witnesses="+witness.WitnessCount+" meanMs="+(watch.Elapsed.TotalMilliseconds/100).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" baselineOnly=true actualGrab=false syntheticMotion=false gpu=false clinicalValidation=false");
        watch.Restart();for(int i=0;i<100;i++)Need(witness.AcceptsMidpoint(stomach.vertices,stomach.vertices),"CT baseline midpoint changed");
        Debug.Log("DCL_CT_FACE_MIDPOINT_COST face="+chosen+" witnesses="+witness.WitnessCount+" meanMs="+(watch.Elapsed.TotalMilliseconds/100).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" baselineOnly=true actualGrab=false movingLiver=false gpu=false clinicalValidation=false");
        var many=new System.Collections.Generic.List<FaceInteriorWitnessProbe>();int attempted=0;
        for(int i=0;i<Math.Min(stomach.indices.Length,30000)&&many.Count<128;i+=3){attempted++;try{many.Add(new FaceInteriorWitnessProbe(reference,stomach.vertices,new[]{stomach.indices[i],stomach.indices[i+1],stomach.indices[i+2]},4,.000001f));}catch(ArgumentException){}}
        Need(many.Count==128,"insufficient known CT baseline faces");double total=0,maximum=0;
        for(int run=0;run<10;run++){watch.Restart();foreach(var sample in many)Need(sample.Accepts(stomach.vertices),"CT face batch changed");double ms=watch.Elapsed.TotalMilliseconds;total+=ms;maximum=Math.Max(maximum,ms);}
        Debug.Log("DCL_CT_FACE_WITNESS_BATCH faces="+many.Count+" witnessesPerFace=15 attempted="+attempted+" meanMs="+(total/10).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" maxMs="+maximum.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" baselineOnly=true spatiallyRepresentative=false actualGrab=false dynamicRefit=false gpu=false clinicalValidation=false");
    }
}
