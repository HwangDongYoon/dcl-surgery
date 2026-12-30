using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Opt-in spleen/neighbour contact guard, follow-up v2 (fail-safe). Engineering proxy only: no measured anatomy,
    // tissue mechanics or clinical contact model.
    // v2 rules: a rejected candidate is never replaced by the rest pose (no snap), and once engaged the guard never
    // lets the spleen continue unchecked; when it cannot check, it holds the last accepted shape and pose.
    public sealed partial class SurgeryWorld
    {
        static readonly bool SpleenOrganContactRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySpleenOrganContact")>=0;
        // Explicit allowlist of segmented neighbours; CT label 50 and vessels are never used as contact surfaces.
        static readonly string[] SpleenNeighbourIds={"liver","stomach","bowel","kidneys"};
        // shortcut: uncalibrated engineering bound; after this many consecutive fully rejected released steps the spleen is held instead of retried every step.
        internal const int SpleenContactHoldAfterRejects=25;
        // shortcut: uncalibrated engineering retry ladder for a rejected released step: partial recovery toward rest by these fractions of the remaining offset.
        static readonly float[] SpleenContactRecoveryFractions={.5f,.25f,.125f};
        SpleenNeighbourContact spleenNeighbourContact;TissueOrganMotion.BufferedCandidate spleenContactBuffer;Matrix4x4 spleenContactBufferFrame;MeshFilter[] spleenContactSelection;
        int spleenContactRejections;bool spleenContactHeld;Vector3 spleenAcceptedPosition;Quaternion spleenAcceptedRotation;
        readonly List<Vector3> spleenContactVertices=new List<Vector3>();
        readonly Dictionary<MeshFilter,(Mesh mesh,Matrix4x4 frame,Bounds bounds,SpleenNeighbourContact.Surface surface,string reason)> spleenNeighbourSurfaces=new Dictionary<MeshFilter,(Mesh,Matrix4x4,Bounds,SpleenNeighbourContact.Surface,string)>();
        internal bool SpleenNeighbourContactEngaged=>spleenNeighbourContact!=null;
        internal bool SpleenNeighbourContactHeld=>spleenNeighbourContact!=null&&spleenContactHeld;
        internal string SpleenContactRefusal {get;private set;}
        internal int SpleenNeighbourContactRejections=>spleenContactRejections;
        // Free organs wait while the guarded spleen is moving; a held spleen does not move, so organs may be grabbed (subject to the reach limit).
        internal bool SpleenNeighbourContactHoldsOrgans=>spleenNeighbourContact!=null&&!spleenContactHeld&&SpleenMotionActive;
        bool OrgansIdleForSpleenContact=>organWork==null&&stomachMotion.Count==0&&bowelMotion.Count==0&&liverMotion.Count==0&&kidneyPair==null&&pendingOmentumFilter==null&&!Array.Exists(organQueued,x=>x)&&!Array.Exists(organReleaseAfter,x=>x);
        // The guard covers every state in which the existing code moves the spleen; outside it the existing code resets the spleen itself.
        bool SpleenContactInScope=>!home&&stage>=6&&stage<=9&&!SpleenRemoved;
        float SpleenContactTolerance=>F("needle.float_tolerance","m");
        // Editor-only placement study offset; zero in player builds and when the guard is off, so default visuals are unchanged.
        // The V59 profile offset (spleen.contact_offset_v59) was removed on 2026-11-13 (user decision): the pressed organ bed leaves no overlap to offset.
        Vector3 SpleenContactPlacementOffset{get{if(!SpleenOrganContactRequested)return Vector3.zero;
#if UNITY_EDITOR
                // Editor-only study override (SpleenPlacementStudy.GrabCheck): offset in cm "x,y,z"; never read in player builds.
                var study=Environment.GetEnvironmentVariable("DCL_SPLEEN_CONTACT_OFFSET_CM");if(!string.IsNullOrEmpty(study)){var a=study.Split(',');return new Vector3(float.Parse(a[0],System.Globalization.CultureInfo.InvariantCulture),float.Parse(a[1],System.Globalization.CultureInfo.InvariantCulture),float.Parse(a[2],System.Globalization.CultureInfo.InvariantCulture))*.01f;}
#endif
                return Vector3.zero;}}

        void RefuseSpleenContact(string reason,string message)
        {SpleenContactRefusal=message;Debug.Log("DCL_SPLEEN_CONTACT refused reason="+reason+" behaviour=grab-refused");}
        void DisengageSpleenNeighbourContact(string reason)
        {if(spleenNeighbourContact==null)return;spleenNeighbourContact=null;spleenContactBuffer=null;spleenContactSelection=null;spleenContactRejections=0;spleenContactHeld=false;Debug.Log("DCL_SPLEEN_CONTACT disengaged reason="+reason);}
        // Holds the last accepted shape and pose: the grip is released and nothing moves until the user grabs the spleen again.
        void HoldSpleenForContact(string reason)
        {
            if(!spleenContactHeld)Debug.LogWarning("DCL_SPLEEN_CONTACT held reason="+reason+" shape=last-accepted snap=false");
            spleenContactHeld=true;spleenContactRejections=0;spleenPoseReturning=false;spleenSettling=false;
            if(spleenMotion.Suspended)spleenMotion.Release();spleenMotion.MarkTransactionBlocked();
            SpleenContactRefusal="비장이 주변 장기에 막혀 멈췄습니다. 비장을 다시 잡아 다른 방향으로 옮기세요.";session.ReportSpleenLimitBlocked(true);
        }
        MeshFilter[] SpleenNeighbourSelection()
        {var selected=new List<MeshFilter>();foreach(var id in SpleenNeighbourIds)if(referenceOrgans.ContainsKey(id))foreach(var host in organDisplay.SelectedFilters(id))if(host!=null&&host.sharedMesh!=null)selected.Add(host);return selected.ToArray();}
        bool SpleenNeighbourSelectionMatches()
        {
            var current=SpleenNeighbourSelection();if(spleenContactSelection==null||current.Length!=spleenContactSelection.Length)return false;
            for(int i=0;i<current.Length;i++)if(current[i]!=spleenContactSelection[i])return false;return spleenNeighbourContact.SourcesMatch();
        }
        // Private world-space copies; the shared liver distance used by asynchronous organ work is never queried here.
        SpleenNeighbourContact.Surface SpleenNeighbourSurface(string id,MeshFilter host,float tolerance,out Bounds bounds,out string reason)
        {
            var mesh=host.sharedMesh;var frame=host.transform.localToWorldMatrix;bounds=SpleenNeighbourContact.WorldBounds(mesh,frame);
            if(spleenNeighbourSurfaces.TryGetValue(host,out var cached)&&cached.mesh==mesh&&cached.frame.Equals(frame)&&cached.bounds.Equals(bounds)){reason=cached.reason;return cached.surface;}
            SpleenNeighbourContact.Surface surface=default;reason=null;float determinant=frame.determinant;
            if(!float.IsFinite(determinant)||determinant==0)reason="frame";
            else
            {
                var local=mesh.vertices;var world=new Vector3[local.Length];for(int i=0;i<local.Length;i++)world[i]=frame.MultiplyPoint3x4(local[i]);
                try{surface=new SpleenNeighbourContact.Surface(id,host,mesh,frame,new SignedMeshDistance(world,mesh.triangles,tolerance));}
                catch(ArgumentException){surface=default;reason="open-or-degenerate";}
            }
            spleenNeighbourSurfaces[host]=(mesh,frame,bounds,surface,reason);return surface;
        }
        // Builds a snapshot against the neighbours as they are now. The guard floor is the in-situ rest capsule, lowered to the
        // current shape where that is already deeper, so an existing overlap may persist or shrink but never grow.
        SpleenNeighbourContact BuildSpleenNeighbourContact(out MeshFilter[] selection)
        {
            var filter=spleen.GetComponent<MeshFilter>();var frame=filter.transform.localToWorldMatrix;float tolerance=SpleenContactTolerance;
            selection=SpleenNeighbourSelection();var candidates=new List<SpleenNeighbourContact.Surface>();var uncheckedBoxes=new List<Bounds>();var excluded=new List<string>();
            foreach(var id in SpleenNeighbourIds)if(referenceOrgans.ContainsKey(id))foreach(var host in organDisplay.SelectedFilters(id))
            {
                if(host==null||host.sharedMesh==null)continue;var surface=SpleenNeighbourSurface(id,host,tolerance,out var bounds,out string reason);
                if(reason!=null){excluded.Add(id+":"+host.name+":"+reason);uncheckedBoxes.Add(bounds);}else candidates.Add(surface);
            }
            var rest=new Vector3[filter.sharedMesh.vertexCount];for(int i=0;i<rest.Length;i++)rest[i]=spleenMotion.RestVertex(i);
            filter.sharedMesh.GetVertices(spleenContactVertices);
            return SpleenNeighbourContact.Create(rest,Matrix4x4.TRS(OperativeSpleenPosition(),Quaternion.identity,Vector3.one),candidates,uncheckedBoxes,tolerance,excluded,spleenContactVertices,frame);
        }
        // Called after a spleen surface hit is resolved and before the local grip field is bound. With the flag on, a grab
        // that the guard cannot check is refused instead of being run unguarded.
        bool PrepareSpleenNeighbourContact()
        {
            SpleenContactRefusal=null;
            if(!SpleenOrganContactRequested)return true;
            DisengageSpleenNeighbourContact("rebind");
            if(DevelopmentPassiveOrgans){RefuseSpleenContact("passive-organ-prototype","주변 장기가 계속 움직이는 설정에서는 비장 접촉 검사를 할 수 없어 비장을 잡지 않았습니다.");return false;}
            if(!SpleenContactInScope)return true;
            if(!OrgansIdleForSpleenContact){RefuseSpleenContact("neighbours-moving","주변 장기 움직임을 반영 중입니다. 잠시 후 비장을 다시 잡으세요.");return false;}
            var frame=spleen.transform.localToWorldMatrix;
            if(!TissueOrganMotion.IsUnitRigidFrame(frame)){RefuseSpleenContact("non-unit-frame","비장 위치를 확인할 수 없어 비장을 잡지 않았습니다.");return false;}
            SpleenNeighbourContact contact;MeshFilter[] selection;
            try{contact=BuildSpleenNeighbourContact(out selection);spleenContactBuffer=new TissueOrganMotion.BufferedCandidate(spleenMotion);spleenContactBufferFrame=frame;}
            catch(Exception error){spleenContactBuffer=null;Debug.LogException(error);RefuseSpleenContact("snapshot","비장과 주변 장기의 위치를 확인할 수 없어 비장을 잡지 않았습니다.");return false;}
            if(!contact.Accepts(spleenContactVertices,frame))
            {
                // Only an unchecked neighbour box can reject the floored current shape.
                spleenContactBuffer=null;RefuseSpleenContact("unchecked-neighbour-near excluded="+string.Join(";",contact.Excluded),"검사할 수 없는 주변 장기와 가까워 비장을 잡지 않았습니다.");return false;
            }
            spleenNeighbourContact=contact;spleenContactSelection=selection;spleenContactRejections=0;spleenContactHeld=false;spleenAcceptedPosition=spleen.transform.position;spleenAcceptedRotation=spleen.transform.rotation;
            Debug.Log("DCL_SPLEEN_CONTACT engaged neighbours="+contact.Engaged+" unchecked="+contact.ForbiddenCount+" excluded="+string.Join(";",contact.Excluded)+" floored="+contact.Floored+" floorOverlap="+contact.FloorOverlap()+" witnesses="+spleenContactVertices.Count+" engineering=true clinical=false");
            return true;
        }
        // Box fast path first: a spleen box clear of every neighbour box cannot touch any of them.
        bool SpleenContactAccepts(IReadOnlyList<Vector3> localVertices,Matrix4x4 frame)
        {
            var contact=spleenNeighbourContact;if(localVertices==null||localVertices.Count==0)return false;
            var box=new Bounds(frame.MultiplyPoint3x4(localVertices[0]),Vector3.zero);for(int i=1;i<localVertices.Count;i++)box.Encapsulate(frame.MultiplyPoint3x4(localVertices[i]));
            if(!float.IsFinite(box.min.x)||!float.IsFinite(box.min.y)||!float.IsFinite(box.min.z)||!float.IsFinite(box.max.x)||!float.IsFinite(box.max.y)||!float.IsFinite(box.max.z))return false;
            box.Expand(2*SpleenContactTolerance);if(!contact.Intersects(box))return true;
            return contact.Accepts(localVertices,frame);
        }
        // A neighbour snapshot that went stale is rebuilt only while every neighbour is idle; otherwise the spleen is held.
        bool RefreshSpleenNeighbourContact()
        {
            if(!OrgansIdleForSpleenContact){HoldSpleenForContact("neighbour-changed-moving");return false;}
            try
            {
                var contact=BuildSpleenNeighbourContact(out var selection);
                if(!contact.Accepts(spleenContactVertices,spleen.transform.localToWorldMatrix)){HoldSpleenForContact("neighbour-changed-unchecked-near");return false;}
                spleenNeighbourContact=contact;spleenContactSelection=selection;Debug.Log("DCL_SPLEEN_CONTACT refreshed neighbours="+contact.Engaged+" unchecked="+contact.ForbiddenCount+" floored="+contact.Floored);return true;
            }
            catch(Exception error){Debug.LogException(error);HoldSpleenForContact("neighbour-changed-snapshot");return false;}
        }
        TissueOrganMotion.BufferedCandidate SpleenContactBuffer(Matrix4x4 frame)
        {
            if(spleenContactBuffer!=null&&spleenContactBufferFrame.Equals(frame))return spleenContactBuffer;
            spleenContactBuffer=null;if(!TissueOrganMotion.IsUnitRigidFrame(frame))return null;
            try{spleenContactBuffer=new TissueOrganMotion.BufferedCandidate(spleenMotion);spleenContactBufferFrame=frame;}catch(ArgumentException){spleenContactBuffer=null;}
            return spleenContactBuffer;
        }
        // Replaces the direct spleen step in TickSpleenMotion.
        void StepSpleenWithNeighbourContact(float step,Vector3 gravity)
        {
            var contact=spleenNeighbourContact;
            if(contact==null){spleenMotion.Step(step,gravity,SpleenSupported);return;}
            if(!SpleenContactInScope){DisengageSpleenNeighbourContact("scope");spleenMotion.Step(step,gravity,SpleenSupported);return;}
            // Held: a drag that continued into the hold is dropped (no pending release is left behind), nothing moves.
            if(spleenContactHeld){if(spleenMotion.Suspended||spleenMotion.ReleasePending){spleenMotion.Release();spleenMotion.MarkTransactionBlocked();}return;}
            if(!SpleenNeighbourSelectionMatches()||!OrgansIdleForSpleenContact){if(!RefreshSpleenNeighbourContact())return;}
            var filter=spleen.GetComponent<MeshFilter>();var frame=filter.transform.localToWorldMatrix;
            var buffer=SpleenContactBuffer(frame);if(buffer==null){HoldSpleenForContact("frame");return;}
            bool releaseStep=spleenMotion.ReleasePending;buffer.Capture();
            spleenMotion.Step(step,gravity,SpleenSupported);
            filter.sharedMesh.GetVertices(spleenContactVertices);
            if(SpleenContactAccepts(spleenContactVertices,frame)){spleenContactRejections=0;return;}
            if(spleenContactRejections==0)Debug.Log("DCL_SPLEEN_CONTACT rejected reason="+spleenNeighbourContact.Diagnose(spleenContactVertices,frame)+" suspended="+spleenMotion.Suspended);
            buffer.Restore();spleenMotion.MarkTransactionBlocked();if(releaseStep)spleenMotion.Release();
            if(spleenMotion.Suspended)return; // held by the user: the shape stays at the last accepted step and follows again once the drag allows it
            // Released: try smaller recovery steps from the accepted shape before giving up for this step.
            foreach(float fraction in SpleenContactRecoveryFractions)
            {
                buffer.Capture();
                bool staged;try{staged=buffer.PrepareRestRecovery(step,fraction);}catch(InvalidOperationException){staged=false;} // an inverted face is a rejected candidate
                if(staged&&SpleenContactAccepts(buffer.Vertices,frame)){buffer.Commit();spleenContactRejections=0;Debug.Log("DCL_SPLEEN_CONTACT partial-recovery fraction="+fraction.ToString("R"));return;}
            }
            if(++spleenContactRejections>=SpleenContactHoldAfterRejects)HoldSpleenForContact("recovery-blocked limit="+SpleenContactHoldAfterRejects);
        }
        // Checks a rigid spleen move (stage 7 lift, return, settlement, support follow) made outside the solver step.
        // A rejected pose is reverted to the last accepted pose; an animation that produced it is stopped and the spleen held.
        bool GuardSpleenRigidPose(bool fromDrag)
        {
            var contact=spleenNeighbourContact;if(contact==null||spleenContactHeld&&!fromDrag)return true;
            var t=spleen.transform;if(t.position==spleenAcceptedPosition&&t.rotation==spleenAcceptedRotation)return true;
            if(!SpleenContactInScope){DisengageSpleenNeighbourContact("scope");return true;}
            if((!SpleenNeighbourSelectionMatches()||!OrgansIdleForSpleenContact)&&!RefreshSpleenNeighbourContact()){t.position=spleenAcceptedPosition;t.rotation=spleenAcceptedRotation;return false;}
            spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(spleenContactVertices);
            if(SpleenContactAccepts(spleenContactVertices,t.localToWorldMatrix)){spleenAcceptedPosition=t.position;spleenAcceptedRotation=t.rotation;return true;}
            t.position=spleenAcceptedPosition;t.rotation=spleenAcceptedRotation;spleenMotion.MarkTransactionBlocked();
            if(fromDrag)session.ReportSpleenLimitBlocked(true);else HoldSpleenForContact("rigid-pose");
            return false;
        }
        // Reach limit for free organs (failure F2 of v1): while the guard is requested, an organ whose reach box could touch the
        // spleen is not moved, because the asynchronous organ transaction does not check the spleen.
        internal bool SpleenNeighbourReachRefused(string organ)
        {
            if(!SpleenOrganContactRequested||spleen==null||!SpleenContactInScope)return false;
            float reach=organ=="kidneys"?F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"):F("explore.organ_contact_max_displacement","m"),tolerance=SpleenContactTolerance;
            var filter=spleen.GetComponent<MeshFilter>();var spleenBox=SpleenNeighbourContact.WorldBounds(filter.sharedMesh,filter.transform.localToWorldMatrix);spleenBox.Expand(2*tolerance);
            foreach(var host in organDisplay.SelectedFilters(organ))
            {
                if(host==null||host.sharedMesh==null)continue;var box=SpleenNeighbourContact.WorldBounds(host.sharedMesh,host.transform.localToWorldMatrix);box.Expand(2*reach);
                if(!float.IsFinite(box.size.x)||!float.IsFinite(box.size.y)||!float.IsFinite(box.size.z)||box.Intersects(spleenBox))return true;
            }
            return false;
        }
    }
}
