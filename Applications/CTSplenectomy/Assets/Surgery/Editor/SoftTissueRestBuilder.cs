using System.IO;
using DCL.SoftTissue;
using UnityEditor;
using UnityEngine;
// E6 asset: the overlap-free rest pose of the CT organ proxies (SoftBodyWorld.Separate, deterministic), keyed by SoftTissueScene.inputSha256.
// The runtime engine loads it instead of separating at stage entry (about 16 s on the Mac Editor).
public static class SoftTissueRestBuilder
{
    public static void Build()
    {
        if(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-noBurstSafety")>=0)Unity.Burst.BurstCompiler.Options.EnableBurstSafetyChecks=false;
        using var scene=new SoftTissueScene(DCL.Surgery.SurgeryProfile.Load(),SoftTissueScene.Organs);var w=scene.world;
        int steps=w.Separate(800,()=>w.contact.CountPenetrating(w,1e-4f));int left=w.contact.CountPenetrating(w,1e-4f);
        if(left>0)throw new System.InvalidOperationException("Rest pose still interpenetrates after "+steps+" steps: "+left);
        // Separate stops at the first overlap-free pose, which is not yet an equilibrium of contact (thickness band), containment, gravity and tethers.
        // Settle under the full dynamics and re-take the rest pose until a round moves no particle more than softtissue.sleep_distance.
        float sleep=DCL.Surgery.SurgeryProfile.Load().Get("softtissue.sleep_distance","m"),drift=float.PositiveInfinity;int rounds=0;
        while(drift>=sleep&&rounds<20)
        {
            for(int s=0;s<120;s++)w.Step(1/60f,8);drift=0;int worst=-1,moving=0;for(int i=0;i<w.ParticleCount;i++){float d=Unity.Mathematics.math.distance(w.positions[i],w.restWorld[i]);if(d>drift){drift=d;worst=i;}if(d>=sleep)moving++;}
            int worstBody=-1;for(int b=0;b<w.bodies.Length;b++)if(worst>=w.bodies[b].first&&worst<w.bodies[b].first+w.bodies[b].count)worstBody=b;
            for(int i=0;i<w.ParticleCount;i++)w.velocities[i]=default;w.Finalise();rounds++;Debug.Log($"DCL_SOFT_TISSUE_REST settle round={rounds} drift={drift*1000:F2}mm moving={moving} worstBody={worstBody} worst={worst} y={w.positions[worst].y:F4} cavity={w.cavity.Distance(w.positions[worst])*1000:F2}mm");
        }
        // Same rest gate as E4: at most 0.01% of the particles deeper than 0.5 mm (wall squeeze).
        left=w.contact.CountPenetrating(w,1e-4f);int deep=w.contact.CountPenetrating(w,5e-4f);if(drift>=sleep||deep>w.ParticleCount/10000)throw new System.InvalidOperationException($"Rest pose did not settle: drift={drift} penetrating={left} deep={deep}");
        string path="Assets/Resources/"+SoftTissueScene.RestResource+".bytes";using(var f=new BinaryWriter(File.Create(path)))SoftTissueScene.WriteRest(f,scene.inputSha256,w.positions);
        AssetDatabase.ImportAsset(path);Debug.Log($"DCL_SOFT_TISSUE_REST steps={steps} settleRounds={rounds} drift={drift*1000:F2}mm restShallow={left} restDeep={deep} particles={w.ParticleCount} key={scene.inputSha256}");
    }
}
