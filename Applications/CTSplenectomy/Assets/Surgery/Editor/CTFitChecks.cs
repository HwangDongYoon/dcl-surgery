using System;
using System.Collections.Generic;
using System.IO;
using DCL.Surgery;
using UnityEngine;

// F3 (loop Q5 a), run with -surgeryCTFit: every metre input follows its CTFitClasses rule exactly, unlisted inputs keep their value, and
// the fitted CT body keeps its table contact and midline while its size grows by ct.fit.scale. Geometric check only; clinical=false.
public static class CTFitChecks
{
    [Serializable] class Raw {public RawParameter[] parameters;}
    [Serializable] class RawParameter {public string id,unit;public float value;}
    [Serializable] class Classes {public Axis[] point;public string[] length;}
    [Serializable] class Axis {public string id,axis;}
    public static void Consistency()
    {
        if(!SurgeryProfile.CTFitRequested)throw new InvalidOperationException("Run with -surgeryCTFit");
        var profile=SurgeryProfile.Load();float s=profile.FitScale;var c=profile.FitPivot;
        var raw=JsonUtility.FromJson<Raw>(Resources.Load<TextAsset>("SurgeryProfile").text);
        var classes=JsonUtility.FromJson<Classes>(Resources.Load<TextAsset>("CTFitClasses").text);
        var axis=new Dictionary<string,int>();foreach(var e in classes.point)axis.Add(e.id,"xyz".IndexOf(e.axis,StringComparison.Ordinal));
        var length=new HashSet<string>(classes.length);int points=0,lengths=0,fixedCount=0;
        foreach(var p in raw.parameters)
        {
            if(p.unit!="m")continue;
            float expected=axis.TryGetValue(p.id,out int a)?c[a]+(p.value-c[a])*s:length.Contains(p.id)?p.value*s:p.value;
            if(axis.ContainsKey(p.id))points++;else if(length.Contains(p.id))lengths++;else fixedCount++;
            float actual=profile.Get(p.id,"m");
            if(Mathf.Abs(actual-expected)>1e-6f*Mathf.Max(1,Mathf.Abs(expected)))throw new InvalidDataException($"CT fit of {p.id}: {actual} != {expected}");
        }
        foreach(var id in new[]{"hand.hover_lift","needle.diameter","drape.half_x","tray.scale.y","softtissue.contact_thickness","tray.position.y"})
            if(axis.ContainsKey(id)||length.Contains(id))throw new InvalidDataException("Real-size input is listed for the CT fit: "+id);
        var bytes=Resources.Load<TextAsset>("CT/body").bytes;Vector3 lo=Vector3.positiveInfinity,hi=Vector3.negativeInfinity,rawLo=lo,rawHi=hi;
        using(var r=new BinaryReader(new MemoryStream(bytes)))
        {int nv=r.ReadInt32();r.ReadInt32();for(int i=0;i<nv;i++){var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());rawLo=Vector3.Min(rawLo,v);rawHi=Vector3.Max(rawHi,v);var f=profile.FitPoint(v);lo=Vector3.Min(lo,f);hi=Vector3.Max(hi,f);}}
        if(Mathf.Abs(lo.y-c.y)>0.001f)throw new InvalidDataException($"Fitted CT body leaves its table contact: dorsal {lo.y} vs pivot {c.y}");
        if(Mathf.Abs((hi.x+lo.x)/2-(rawHi.x+rawLo.x)/2*s)>0.001f)throw new InvalidDataException("Fitted CT body leaves the midline");
        var size=hi-lo;var rawSize=rawHi-rawLo;
        for(int k=0;k<3;k++)if(Mathf.Abs(size[k]-rawSize[k]*s)>1e-4f)throw new InvalidDataException("Fitted CT body size is not uniform");
        var spleen=profile.Vector("spleen.initial_position","m");
        if(spleen.x<lo.x||spleen.x>hi.x||spleen.y<lo.y||spleen.y>hi.y||spleen.z<lo.z||spleen.z>hi.z)throw new InvalidDataException("Fitted spleen start leaves the fitted body bounds");
        if(profile.Get("cut.half_length","m")*2>size.z)throw new InvalidDataException("Fitted incision is longer than the fitted body");
        Debug.Log($"DCL_CT_FIT PASS scale={s:F3} pivot={c.x:F3},{c.y:F3},{c.z:F3} points={points} lengths={lengths} fixed={fixedCount} body={size.x*1000:F0}x{size.y*1000:F0}x{size.z*1000:F0}mm (raw {rawSize.x*1000:F0}x{rawSize.y*1000:F0}x{rawSize.z*1000:F0}) dorsal={lo.y:F4} incision={profile.Get("cut.half_length","m")*2000:F0}mm clinical=false");
    }
}
