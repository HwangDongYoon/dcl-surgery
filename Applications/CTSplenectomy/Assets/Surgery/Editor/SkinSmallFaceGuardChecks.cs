using System;
using System.Collections.Generic;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
public static class SkinSmallFaceGuardChecks
{
 public static void Check(){var t=typeof(SutureSkinBridge);const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;var full=t.GetMethod("FacesValid",flags);var subset=t.GetMethod("FacesValidSubset",flags);int[] triangles={0,1,2};const float floor=1e-12f;bool Valid(float originalArea,float currentArea,bool flip,bool selected){var world=new[]{Vector3.zero,new Vector3(1,0,0),new Vector3(0,flip?-currentArea:currentArea,0)};var normals=new[]{new Vector3(0,0,originalArea)};return selected?(bool)subset.Invoke(null,new object[]{triangles,world,normals,floor,1,new List<int>{0}}):(bool)full.Invoke(null,new object[]{triangles,world,normals,floor,1});}foreach(bool selected in new[]{false,true}){if(!Valid(2e-13f,2e-13f,false,selected)||Valid(2e-13f,1e-13f,false,selected)||Valid(2e-13f,2e-13f,true,selected)||Valid(2e-12f,1e-12f,false,selected)||Valid(0,1e-13f,false,selected))throw new Exception("small face guard regression selected="+selected);}Debug.Log("DCL_SKIN_SMALL_FACE_GUARD PASS original=true halfAreaRejected=true inversionRejected=true standardFloor=true degenerateRejected=true synthetic=true clinical=false");}
}
