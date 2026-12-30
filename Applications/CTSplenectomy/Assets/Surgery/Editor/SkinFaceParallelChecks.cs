using System;
using System.Reflection;
using UnityEngine;
using DCL.Surgery;
public static class SkinFaceParallelChecks
{
    public static void Check()
    {
        var method=typeof(SutureSkinBridge).GetMethod("FacesValid",BindingFlags.NonPublic|BindingFlags.Static);if(method==null)throw new Exception("Missing face guard");
        const int faces=32768;var triangles=new int[faces*3];var vertices=new Vector3[triangles.Length];var normals=new Vector3[faces];
        for(int i=0;i<faces;i++){int at=i*3;triangles[at]=at;triangles[at+1]=at+1;triangles[at+2]=at+2;vertices[at]=new Vector3(i,0,0);vertices[at+1]=new Vector3(i,1,0);vertices[at+2]=new Vector3(i,0,1);normals[i]=Vector3.right;}
        bool Run(int chunks)=>(bool)method.Invoke(null,new object[]{triangles,vertices,normals,.001f,chunks});
        foreach(int scenario in new[]{-1,0,faces/2,faces-1})
        {
            if(scenario>=0){int at=scenario*3;vertices[at+2]=vertices[at+1];}
            bool expected=scenario<0;if(Run(1)!=expected||Run(8)!=expected)throw new Exception("Face guard mismatch scenario="+scenario);
            var times=new double[2,60];var watch=new System.Diagnostics.Stopwatch();for(int repeat=0;repeat<60;repeat++)for(int version=0;version<2;version++){watch.Restart();bool actual=Run(version==0?1:8);watch.Stop();if(actual!=expected)throw new Exception("Unstable face guard");times[version,repeat]=watch.Elapsed.TotalMilliseconds;}
            var a=new double[60];var b=new double[60];for(int i=0;i<60;i++){a[i]=times[0,i];b[i]=times[1,i];}Array.Sort(a);Array.Sort(b);Debug.Log("DCL_SKIN_FACE_GUARD_TEST scenario="+scenario+" serialMedianMs="+a[30].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" parallelMedianMs="+b[30].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" expected="+expected+" synthetic=true gpu=false");
            if(scenario>=0){int at=scenario*3;vertices[at+2]=new Vector3(scenario,0,1);}
        }
        vertices[2]=new Vector3(0,0,-1);if(Run(1)||Run(8))throw new Exception("Inverted triangle accepted");Debug.Log("DCL_SKIN_FACE_GUARD_SELF_TEST PASS valid=true degenerate-first-middle-last=true inverted=true retry=true gpu=false");
    }
}
