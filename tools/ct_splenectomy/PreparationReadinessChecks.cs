using System;
using System.Text.Json;
using DCL.Surgery;

// Source-only checks: no Unity engine, player, user save, or clinical assertion.
class PreparationReadinessChecks
{
    static int checks;
    static void Need(bool ok,string message){checks++;if(!ok)throw new Exception(message);}
    static void Before(PreparationReadiness p)
    {
        string key;
        while((key=p.BeforeScrub)!=null){
            if(key=="bladder"&&p.bladder==""||key=="prepuce"&&p.prepuce=="")p.Choose(key,"not-needed");
            if(key=="performer"&&p.performer=="")p.Choose(key,"same");
            if(key=="scrub"&&p.scrub=="")p.Choose(key,"rub");
            if(key=="gloves"&&p.gloves=="")p.Choose(key,"closed");
            Need(p.Confirm(key,false),"before scrub "+key);
        }
    }
    static void After(PreparationReadiness p)
    {
        string key;
        while((key=p.BeforeDrape)!=null){
            if(key=="scrub")p.Choose(key,"brush");if(key=="gloves")p.Choose(key,"open");
            Need(p.Confirm(key,true),"before draping "+key);
        }
    }
    static void Main()
    {
        var p=new PreparationReadiness();
        Need(!p.Confirm("final-application",true),"final confirmation cannot bypass initial/team readiness");
        Need(!p.Confirm("gown",false),"out-of-order gown");
        Need(!p.Choose("bladder","always"),"unknown indication");
        Before(p);Need(p.TeamReady,"same performer must be sterile before scrub");
        Need(!p.Confirm("field",true),"cannot skip final application/contact");
        Need(!p.Confirm("zones",false),"duplicate confirmation");
        After(p);Need(p.BeforeDrape==null&&p.Valid(),"ready state validates");
        p.fullDrapeDirection=4;Need(p.Copy().Valid(),"completed full drape roundtrip");
        var json=JsonSerializer.Serialize(p,new JsonSerializerOptions{IncludeFields=true,IgnoreReadOnlyProperties=true});
        var restored=JsonSerializer.Deserialize<PreparationReadiness>(json,new JsonSerializerOptions{IncludeFields=true});
        Need(restored.Valid()&&restored.fullDrapeDirection==4&&restored.TeamReady,"public saved fields roundtrip; Unity serializer still requires native regression");
        var copy=p.Copy();copy.confirmations[0]="gloved";Need(!copy.Valid()&&p.Valid(),"copy isolation and fabricated saved order rejected");
        p.Contaminate();Need(p.BeforeScrub=="attire"&&!p.TeamReady&&p.fullDrapeDirection==0&&p.Valid(),"contamination invalidates sterile confirmations/full drape, keeps initial preparation");
        Need(p.Has("rough-scrub")&&p.Has("clipped"),"contamination does not force reclipping");
        Before(p);After(p);Need(p.Valid(),"reprepare");
        foreach(string glove in new[]{"closed","open","assisted"})foreach(string scrub in new[]{"brush","rub"}){
            var alternative=new PreparationReadiness{performer="other",gloves=glove,scrub=scrub};
            Before(alternative);Need(!alternative.TeamReady&&alternative.Has("sterile-performer"),"separate final scrub performer");
            After(alternative);Need(alternative.TeamReady&&alternative.Valid(),"one alternative team path");
        }
        var needed=new PreparationReadiness{bladder="needed",prepuce="needed"};
        Need(needed.Label("bladder").Contains("필요:"),"indicated bladder instructions");
        Need(needed.Label("prepuce").Contains("필요:"),"indicated prepuce instructions");Before(needed);After(needed);Need(needed.bladder=="needed"&&needed.prepuce=="needed"&&needed.Valid(),"indicated path retains necessary treatment choice");
        Need(PreparationReadiness.AcceptFullDirection(0,1,0,0),"first side");
        Need(!PreparationReadiness.AcceptFullDirection(0,0,1,0),"cranial first rejected");
        Need(!PreparationReadiness.AcceptFullDirection(1,1,0,1),"same side twice rejected");
        Need(PreparationReadiness.AcceptFullDirection(1,-1,0,1),"opposite side");
        Need(PreparationReadiness.AcceptFullDirection(2,0,1,1),"cranial after sides");
        Need(!PreparationReadiness.AcceptFullDirection(2,0,-1,1),"caudal out of order");
        Need(PreparationReadiness.AcceptFullDirection(3,0,-1,1),"caudal last");
        Need(!PreparationReadiness.AcceptFullDirection(3,float.NaN,-1,1),"nonfinite direction rejected");
        Need(!new PreparationReadiness{confirmations=new[]{"zones","zones"}}.Valid(),"duplicate save rejected");
        Need(!new PreparationReadiness{scrub="unknown"}.Valid(),"unknown saved choice rejected");
        CheckSavedFullDrape();CheckRestoredChoices();
        Console.WriteLine("PREPARATION_READINESS_SOURCE_CHECKS PASS assertions="+checks+" clinicalValidation=false engineLaunches=0");
    }
    static string Snapshot(PreparationReadiness p) => JsonSerializer.Serialize(p,new JsonSerializerOptions{IncludeFields=true,IgnoreReadOnlyProperties=true});
    static void CheckSavedFullDrape()
    {
        var ready=new PreparationReadiness();Before(ready);After(ready);
        for(int direction=0;direction<=PreparationReadiness.FullDirections.Length;direction++){
            var saved=ready.Copy();saved.fullDrapeDirection=direction;
            float amount=(float)direction/PreparationReadiness.FullDirections.Length;
            bool done=direction==PreparationReadiness.FullDirections.Length;
            string before=Snapshot(saved);
            Need(PreparationReadiness.ValidSavedFullDrape(saved,amount,done),"valid saved partial/full "+direction);
            Need(!PreparationReadiness.ValidSavedFullDrape(saved,amount,!done),"action/direction mismatch "+direction);
            if(!done)Need(!PreparationReadiness.ValidSavedFullDrape(saved,1,true),"full amount/action without directional completion "+direction);
            if(direction>0)Need(!PreparationReadiness.ValidSavedFullDrape(saved,0,false),"direction with missing amount "+direction);
            Need(Snapshot(saved)==before,"read-only cross-validation cannot mutate supplied/live alias "+direction);
        }
        Need(PreparationReadiness.ValidSavedFullDrape(null,1,true),"legacy no optional fields remains separate");
        var legacy=new PreparationReadiness{legacyFullDrape=true};
        Need(PreparationReadiness.ValidSavedFullDrape(legacy.Copy(),1,true),"legacy migrated completion survives resave without inventing directions");
        Need(!PreparationReadiness.ValidSavedFullDrape(legacy,0,false),"legacy completion marker cannot mark an incomplete drape");
        legacy.fullDrapeDirection=1;Need(!legacy.Valid(),"legacy completion and new direction cannot coexist");
        legacy.Contaminate();Need(!legacy.legacyFullDrape&&PreparationReadiness.ValidSavedFullDrape(legacy,0,false),"reprepare clears legacy qualification");
    }
    static void CheckRestoredChoices()
    {
        foreach(string key in new[]{"bladder","prepuce","performer","scrub","gloves"}){
            var p=new PreparationReadiness();
            while(p.BeforeScrub!=key){
                string prior=p.BeforeScrub;
                if(prior=="bladder"||prior=="prepuce")p.Choose(prior,"not-needed");
                if(prior=="performer")p.Choose(prior,"same");if(prior=="scrub")p.Choose(prior,"rub");
                Need(p.Confirm(prior,false),"choice prerequisite "+prior);
            }
            string[] values=key=="bladder"||key=="prepuce"?new[]{"not-needed","needed"}:key=="performer"?new[]{"same","other"}:key=="scrub"?new[]{"brush","rub"}:new[]{"closed","open","assisted"};
            Need(p.ChoiceIndex(key,values)==-1&&!p.CanConfirm(key,false),"empty display and disabled confirmation "+key);
            foreach(string value in values){
                Need(p.Choose(key,value),"select "+key);
                var saved=JsonSerializer.Deserialize<PreparationReadiness>(Snapshot(p),new JsonSerializerOptions{IncludeFields=true});
                string before=Snapshot(saved);int index=saved.ChoiceIndex(key,values);
                Need(index>=0&&values[index]==value&&saved.CanConfirm(key,false),"restored displayed choice and confirmation agree "+key);
                Need(Snapshot(saved)==before&&!saved.Has(key),"reading display does not emit confirmation or alter saved choice "+key);
            }
        }
    }
}
