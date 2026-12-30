using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using DCL.Surgery;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace DCL.SoftTissue
{
    // Assembles the abdominal soft-tissue world: the five CT organ proxies as shape-matched, volume-preserving bodies inside the peritoneal
    // cavity field ("DCLSTC01" from CavityBuilder). Material numbers come from SurgeryProfile.json (softtissue.*). clinicalValidation=false.
    public sealed class SoftTissueScene : IDisposable
    {
        public static readonly string[] Organs={"liver","stomach","bowel","kidneys","candidate50"};
        public readonly SoftBodyWorld world;public readonly OrganProxy[] organs;public readonly float wallThickness;
        // SHA-256 over the proxy and cavity assets and the profile values the solver reads: the baked rest pose (DCLSTR01) is valid only for this key.
        public readonly string inputSha256;
        public static CavityField ReadCavity(byte[] bytes,out float wall,out string sourceSha256)
        {
            using var r=new BinaryReader(new MemoryStream(bytes));if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DCLSTC01")throw new InvalidDataException("Invalid cavity signature");
            sourceSha256=r.ReadString();wall=r.ReadSingle();var origin=new float3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());float cell=r.ReadSingle();var size=new int3(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
            var field=new CavityField(size,origin,cell,Allocator.Persistent);for(int i=0;i<field.values.Length;i++)field.values[i]=r.ReadSingle();return field;
        }
        public SoftTissueScene(SurgeryProfile profile,IReadOnlyList<string> names)
        {
            // Under -surgeryCTFit the baked (unfitted) proxies and cavity map into the fitted CT frame. The scaled rest is no equilibrium (contact
            // gaps open, gravity sag does not scale), so the fitted frame has its own baked rest, keyed with the fit.
            if(SurgeryProfile.CTFitRequested&&profile.FitPitch!=0)throw new InvalidOperationException("Soft-tissue engine has no pitched CT fit (#225); ct.fit pitch "+profile.FitPitch);
            fitScale=SurgeryProfile.CTFitRequested?profile.FitScale:1;fitPivot=profile.FitPivot;
            organs=new OrganProxy[names.Count];int particles=0,tris=0;var key=new MemoryStream();var edgeLists=new List<int2>[names.Count];var stretchCounts=new int[names.Count];
            for(int o=0;o<names.Count;o++){var proxyBytes=Resources.Load<TextAsset>("SoftTissue/"+names[o]+"-proxy").bytes;key.Write(proxyBytes,0,proxyBytes.Length);organs[o]=OrganProxy.Read(proxyBytes);particles+=organs[o].vertices.Length;tris+=organs[o].triangles.Length;edgeLists[o]=EdgesOf(organs[o].triangles,out stretchCounts[o]);}
            int edgeCount=0;foreach(var e in edgeLists)edgeCount+=e.Count;
            world=new SoftBodyWorld(particles,edgeCount,tris,names.Count);
            float stretch=profile.Get("softtissue.stretch_compliance","ratio"),bend=profile.Get("softtissue.bend_compliance","ratio"),shape=profile.Get("softtissue.shape_stiffness","ratio"),anchor=profile.Get("softtissue.anchor_stiffness","ratio"),margin=profile.Get("softtissue.wall_margin","m");
            int pFirst=0,tFirst=0,eFirst=0;
            for(int o=0;o<names.Count;o++)
            {
                // Wall clearance is the margin only: adding the render embedding offsets (1-5.6 mm) shrinks the packed cavity below the organ volume.
                var proxy=organs[o];
                for(int i=0;i<proxy.vertices.Length;i++){world.positions[pFirst+i]=Fit(proxy.vertices[i]);world.inverseMass[pFirst+i]=1;world.thickness[pFirst+i]=margin;}
                for(int k=0;k<proxy.triangles.Length;k++)world.triangles[tFirst+k]=proxy.triangles[k]+pFirst;
                for(int e=0;e<edgeLists[o].Count;e++){var ij=edgeLists[o][e]+pFirst;world.edges[eFirst+e]=ij;world.edgeRest[eFirst+e]=math.distance(world.positions[ij.x],world.positions[ij.y]);world.edgeCompliance[eFirst+e]=e<stretchCounts[o]?stretch:bend;}
                world.bodies[o]=new SoftBodyWorld.Body{first=pFirst,count=proxy.vertices.Length,triFirst=tFirst,triCount=proxy.triangles.Length,volumeCompliance=0,shapeStiffness=shape,anchorStiffness=anchor};
                pFirst+=proxy.vertices.Length;tFirst+=proxy.triangles.Length;eFirst+=edgeLists[o].Count;
            }
            var cavityBytes=Resources.Load<TextAsset>("SoftTissue/cavity").bytes;key.Write(cavityBytes,0,cavityBytes.Length);world.cavity=ReadCavity(cavityBytes,out wallThickness,out _);
            if(SurgeryProfile.CTFitRequested){var cavity=world.cavity;cavity.origin=Fit(cavity.origin);cavity.cell*=fitScale;for(int i=0;i<cavity.values.Length;i++)cavity.values[i]*=fitScale;world.cavity=cavity;wallThickness*=fitScale;}
            world.gravity=new float3(0,-profile.Get("softtissue.gravity","m"),0);world.damping=profile.Get("softtissue.damping","ratio");world.Finalise();
            world.contact=new OrganContact(world,profile.Get("softtissue.contact_thickness","m"),profile.Get("softtissue.contact_cell","m"),profile.Get("softtissue.contact_depth","m"));
            world.maxTravel=world.contact.thickness*profile.Get("softtissue.travel_share","ratio");
            var values=string.Join(",",stretch.ToString("R"),bend.ToString("R"),shape.ToString("R"),anchor.ToString("R"),margin.ToString("R"),world.gravity.y.ToString("R"),world.damping.ToString("R"),world.contact.thickness.ToString("R"),world.contact.cell.ToString("R"),world.contact.penetrationDepth.ToString("R"),world.maxTravel.ToString("R"),string.Join("|",names));
            if(SurgeryProfile.CTFitRequested)values+=",fit="+fitScale.ToString("R")+","+fitPivot.x.ToString("R")+","+fitPivot.y.ToString("R")+","+fitPivot.z.ToString("R");
            var valueBytes=System.Text.Encoding.UTF8.GetBytes(values);key.Write(valueBytes,0,valueBytes.Length);using(var sha=SHA256.Create())inputSha256=BitConverter.ToString(sha.ComputeHash(key.ToArray())).Replace("-","").ToLowerInvariant();
        }
        public static string RestResource=>SurgeryProfile.CTFitRequested?"SoftTissue/rest-ctfit":"SoftTissue/rest";
        // Baked overlap-free rest pose (SoftTissueRestBuilder runs Separate offline; at runtime it costs about 16 s). Replaces the CT pose as rest.
        public static void WriteRest(BinaryWriter w,string inputSha256,NativeArray<float3> positions)
        {w.Write(System.Text.Encoding.ASCII.GetBytes("DCLSTR01"));w.Write(inputSha256);w.Write(positions.Length);foreach(var p in positions){w.Write(p.x);w.Write(p.y);w.Write(p.z);}}
        public void LoadRest(byte[] bytes)
        {
            using var r=new BinaryReader(new MemoryStream(bytes));if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DCLSTR01")throw new InvalidDataException("Invalid rest signature");
            if(r.ReadString()!=inputSha256)throw new InvalidDataException("Baked rest pose is stale: rebuild it with SoftTissueRestBuilder.Build");
            if(r.ReadInt32()!=world.ParticleCount)throw new InvalidDataException("Rest particle count");
            for(int i=0;i<world.ParticleCount;i++)world.positions[i]=new float3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            for(int i=0;i<world.ParticleCount;i++)world.velocities[i]=float3.zero;world.Finalise();
        }
        // Stretch edges, then bending edges across each shared edge (shared with the E1 fixture).
        public static List<int2> EdgesOf(int3[] tris,out int stretchCount)
        {
            var stretch=new HashSet<long>();var opposite=new Dictionary<long,int>();var list=new List<int2>();var bend=new List<int2>();
            foreach(var f in tris)for(int k=0;k<3;k++){int a=f[k],b=f[(k+1)%3],c=f[(k+2)%3];long key=((long)math.min(a,b)<<32)|(uint)math.max(a,b);if(stretch.Add(key))list.Add(new int2(a,b));if(opposite.TryGetValue(key,out int o))bend.Add(new int2(o,c));else opposite[key]=c;}
            stretchCount=list.Count;list.AddRange(bend);return list;
        }
        readonly float fitScale;readonly float3 fitPivot;
        float3 Fit(float3 p)=>fitScale==1?p:(float3)fitPivot+(p-(float3)fitPivot)*fitScale;
        // ponytail: the opt-in soft-tissue engine (-surgerySoftTissueEngine) has no pitched fit: its baked cavity is an axis-aligned grid a
        // pitch cannot turn, so with a nonzero ct.fit pitch (#225) it refuses (the caller faults back to the default organ motion). Re-bake
        // the cavity and rest in the pitched frame if the engine is revived.
        public void Dispose(){world.contact?.Dispose();world.cavity.Dispose();world.Dispose();foreach(var o in organs)o.Dispose();}
    }
}
