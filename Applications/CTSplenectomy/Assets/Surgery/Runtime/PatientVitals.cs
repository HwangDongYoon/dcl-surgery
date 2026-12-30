using System;

namespace DCL.Surgery
{
    // Heart rate and blood pressure from the volume of blood lost. Teaching model, not for clinical use: clinicalValidation=false.
    // Lost blood is added up; pressure and heart rate follow it by relations measured in anaesthetised dogs (Kim 2022, Diniz 2018).
    // The bleeding rate of an open vessel is a design choice, no source was found. Not modelled: depth of anaesthesia, drugs, heart disease,
    // reflexes from traction, blood from the spleen's side of a cut. Stopping the bleeding only stops the fall; pressure returns with fluid.
    // Knows nothing of the scene: it takes the state of each vessel and never changes how a gesture is judged.
    public enum VesselFlow { Closed, Ooze, Pressed, Open }
    public enum VitalsLevel { Stable, Caution, Danger }

    [Serializable] public struct VitalsRules
    {
        public float weight;                          // kg
        public float bloodVolume;                     // mL per kg
        public float heartRate,systolic,mean,diastolic; // before any loss, under anaesthesia
        public float referenceLoss;                   // fraction of the blood volume at which the next two were measured
        public float pressureLeft,heartRateRise;      // ratio of the pressure left, and rise of the heart rate, at that loss
        public float openFlow;                        // mL per kg and minute from one open vessel at the starting pressure
        public float pressedFlow,oozeFlow;            // ratio of openFlow
        public float fluidKept;                       // ratio of given fluid that stays in the vessels
        public float fluidDose,fluidTime;             // mL per kg of one dose, and the s it runs in
        public float cautionBelow,dangerBelow;        // mean pressure, mmHg
        public float examStopBelow;                        // mean pressure under which an exam ends, mmHg (design choice)
        public float pressureLag,heartRateLag;        // s
        public float oxygen,breathTime;               // saturation (ratio) and s of one breath: shown on the monitor, they answer to nothing
        public float Volume=>weight*bloodVolume;

        public static VitalsRules Load(SurgeryProfile p)=>new VitalsRules
        {
            weight=PatientChoice.IsPharaoh?p.Get("vitals.weight_pharaoh","kg"):p.Get("vitals.weight_golden","kg"),bloodVolume=p.Get("vitals.blood_volume","ml_per_kg"),
            heartRate=p.Get("vitals.heart_rate","per_min"),systolic=p.Get("vitals.pressure_systolic","mmHg"),mean=p.Get("vitals.pressure_mean","mmHg"),diastolic=p.Get("vitals.pressure_diastolic","mmHg"),
            referenceLoss=p.Get("vitals.reference_loss","ratio"),pressureLeft=p.Get("vitals.pressure_left","ratio"),heartRateRise=p.Get("vitals.heart_rate_rise","ratio"),
            openFlow=p.Get("vitals.flow_open","ml_per_kg_min"),pressedFlow=p.Get("vitals.flow_pressed","ratio"),oozeFlow=p.Get("vitals.flow_ooze","ratio"),fluidKept=p.Get("vitals.fluid_kept","ratio"),fluidDose=p.Get("vitals.fluid_dose","ml_per_kg"),fluidTime=p.Get("vitals.fluid_time","s"),
            cautionBelow=p.Get("vitals.caution_below","mmHg"),dangerBelow=p.Get("vitals.danger_below","mmHg"),examStopBelow=p.Get("vitals.exam_stop_below","mmHg"),pressureLag=p.Get("vitals.pressure_lag","s"),heartRateLag=p.Get("vitals.heart_rate_lag","s"),
            oxygen=p.Get("vitals.oxygen_saturation","ratio"),breathTime=p.Get("breathing.period","s")
        };
        public bool Valid()
        {
            foreach(var value in new[]{weight,bloodVolume,heartRate,systolic,mean,diastolic,referenceLoss,pressureLeft,openFlow,fluidDose,fluidTime,pressureLag,heartRateLag})if(!float.IsFinite(value)||value<=0)return false;
            foreach(var value in new[]{heartRateRise,pressedFlow,oozeFlow,fluidKept})if(!float.IsFinite(value)||value<0)return false;
            return referenceLoss<1&&pressureLeft<1&&pressedFlow<=1&&oozeFlow<=1&&fluidKept<=1&&diastolic<mean&&mean<systolic&&examStopBelow>0&&examStopBelow<dangerBelow&&dangerBelow<cautionBelow&&cautionBelow<=mean;
        }
    }

    public struct VitalsReading { public float heartRate,systolic,mean,diastolic,lostMl,lostFraction; public VitalsLevel level; }
    // Optional in a save: without it the patient has lost no blood. A save from before the fluid has zeros in the last five.
    [Serializable] public sealed class SavedVitals { public float[] lostMl; public float keptMl,mean,heartRate; public bool heartRateFixed; public float fluidLeftMl,fluidGivenMl,lostAtFluidMl,lowestMean,dangerSeconds,inGauzeMl; }

    public sealed class PatientVitals
    {
        const float LongestStep=1; // s; a longer frame is cut up, so the result does not depend on the frame rate
        readonly VitalsRules rules;readonly float[] lost;readonly bool heartRateFixed;
        float kept,mean,heartRate,fluidLeft,fluidGiven,lostAtFluid,lowest,danger;

        // heartRateFixed: this patient's heart rate does not answer to blood loss, as measured by Kim 2022.
        public PatientVitals(VitalsRules rules,int vessels,bool heartRateFixed=false)
        {
            if(!rules.Valid())throw new ArgumentException("Invalid vitals rules");if(vessels<1)throw new ArgumentException("Vitals need a vessel");
            this.rules=rules;this.heartRateFixed=heartRateFixed;lost=new float[vessels];mean=lowest=rules.mean;heartRate=rules.heartRate;
        }

        public float ExamStopBelow=>rules.examStopBelow;
        public float LostMl{get{float sum=0;foreach(var value in lost)sum+=value;return sum;}}
        public float LostFrom(int vessel)=>lost[vessel];
        public float InGauzeMl{get;private set;} // of the lost blood, what a gauze took up; the rest stands in the abdomen
        public void Soak(float ml){if(float.IsFinite(ml)&&ml>0)InGauzeMl=Math.Min(LostMl,InGauzeMl+ml);}
        public float FluidGivenMl=>fluidGiven;
        public bool FluidRunning{get;private set;}
        public float LowestMean=>lowest;
        public float DangerSeconds=>danger;
        // Share of the blood volume that is missing after the fluid that stayed in the vessels.
        float Deficit=>Math.Min(1,Math.Max(0,(LostMl-kept)/rules.Volume));
        float Flow(VesselFlow state)=>state==VesselFlow.Open?1:state==VesselFlow.Pressed?rules.pressedFlow:state==VesselFlow.Ooze?rules.oozeFlow:0;

        public void Tick(float seconds,VesselFlow[] vessels)
        {
            if(vessels==null||vessels.Length!=lost.Length)throw new ArgumentException("One state per vessel");
            if(!float.IsFinite(seconds)||seconds<=0)return;
            int steps=(int)Math.Ceiling(seconds/LongestStep);float step=seconds/steps;
            for(int i=0;i<steps;i++)
            {
                // Less pressure, less flow: in proportion (design choice). No more can be lost than there is.
                float open=rules.openFlow*rules.weight/60*step*mean/rules.mean,left=Math.Max(0,rules.Volume+kept-LostMl);
                for(int v=0;v<lost.Length;v++){float drop=Math.Min(left,open*Flow(vessels[v]));lost[v]+=drop;left-=drop;}
                // ponytail: one straight line. Measured up to referenceLoss, continued beyond it; the heart rate stops rising there. A table if graded data is found.
                float share=Deficit/rules.referenceLoss,wantMean=rules.mean*Math.Max(0,1-(1-rules.pressureLeft)*share),wantRate=rules.heartRate*(1+(heartRateFixed?0:rules.heartRateRise)*Math.Min(1,share));
                mean+=(wantMean-mean)*(1-(float)Math.Exp(-step/rules.pressureLag));heartRate+=(wantRate-heartRate)*(1-(float)Math.Exp(-step/rules.heartRateLag));
                lowest=Math.Min(lowest,mean);if(mean<rules.dangerBelow)danger+=step;
            }
        }
        // ponytail: the kept share stays for good; real fluid leaves the vessels over the next hour.
        public void GiveFluid(float ml){if(float.IsFinite(ml)&&ml>0)kept+=ml*rules.fluidKept;}

        // The anaesthetist on the screen (user decision 2026-12-27): when nothing bleeds and the mean pressure is below the caution level, one dose runs in.
        // It waits while a vessel bleeds. One dose for each bleeding; a second one needs new blood loss (design choice).
        public void Anaesthetist(float seconds,bool bleeding)
        {
            FluidRunning=false;if(bleeding||!float.IsFinite(seconds)||seconds<=0)return;
            float dose=rules.fluidDose*rules.weight;if(fluidLeft<=0&&mean<rules.cautionBelow&&LostMl>lostAtFluid){fluidLeft=dose;lostAtFluid=LostMl;}
            if(fluidLeft<=0)return;float ml=Math.Min(fluidLeft,dose/rules.fluidTime*seconds);fluidLeft-=ml;if(fluidLeft<0.01f)fluidLeft=0;fluidGiven+=ml;GiveFluid(ml);FluidRunning=fluidLeft>0;
        }

        // Kim 2022: systolic, mean and diastolic pressure fell by the same share (32, 31 and 29 %), so one ratio moves all three.
        public float Oxygen=>rules.oxygen; public float Breaths=>rules.breathTime>0?60/rules.breathTime:0; // per min
        public VitalsReading Now=>new VitalsReading{heartRate=heartRate,mean=mean,systolic=rules.systolic*mean/rules.mean,diastolic=rules.diastolic*mean/rules.mean,lostMl=LostMl,lostFraction=LostMl/rules.Volume,
            level=mean<rules.dangerBelow?VitalsLevel.Danger:mean<rules.cautionBelow?VitalsLevel.Caution:VitalsLevel.Stable};

        public SavedVitals Save()=>new SavedVitals{lostMl=(float[])lost.Clone(),keptMl=kept,mean=mean,heartRate=heartRate,heartRateFixed=heartRateFixed,fluidLeftMl=fluidLeft,fluidGivenMl=fluidGiven,lostAtFluidMl=lostAtFluid,lowestMean=lowest,dangerSeconds=danger,inGauzeMl=InGauzeMl};
        public static bool Valid(SavedVitals s,VitalsRules rules,int vessels)
        {
            if(s==null||s.lostMl==null||s.lostMl.Length!=vessels||!float.IsFinite(s.keptMl)||s.keptMl<0||!float.IsFinite(s.mean)||s.mean<0||s.mean>rules.mean+0.01f||!float.IsFinite(s.heartRate)||s.heartRate<rules.heartRate-0.01f||s.heartRate>rules.heartRate*(1+rules.heartRateRise)+0.01f)return false;
            foreach(var value in new[]{s.fluidLeftMl,s.fluidGivenMl,s.lostAtFluidMl,s.lowestMean,s.dangerSeconds,s.inGauzeMl})if(!float.IsFinite(value)||value<0)return false;
            if(s.fluidLeftMl>rules.fluidDose*rules.weight+0.01f||s.lowestMean>rules.mean+0.01f)return false;
            float sum=0;foreach(var value in s.lostMl){if(!float.IsFinite(value)||value<0)return false;sum+=value;}return sum<=rules.Volume+s.keptMl+1&&s.inGauzeMl<=sum+1;
        }
        public static PatientVitals Load(SavedVitals s,VitalsRules rules,int vessels)
        {
            if(!Valid(s,rules,vessels))throw new ArgumentException("Invalid saved vitals");
            var result=new PatientVitals(rules,vessels,s.heartRateFixed){kept=s.keptMl,mean=s.mean,heartRate=s.heartRate,fluidLeft=s.fluidLeftMl,fluidGiven=s.fluidGivenMl,lostAtFluid=s.lostAtFluidMl,lowest=s.lowestMean>0?s.lowestMean:s.mean,danger=s.dangerSeconds,InGauzeMl=s.inGauzeMl,FluidRunning=s.fluidLeftMl>0};Array.Copy(s.lostMl,result.lost,vessels);return result;
        }

        // Every build runs this (BuildMac) and stops when the numbers leave the published ones or the design calculation.
        public static void Check(SurgeryProfile profile){var rules=VitalsRules.Load(profile);UnityEngine.Debug.Log("DCL_VITALS_SELF_TEST PASS "+SelfTest(rules));}
        public static string SelfTest(VitalsRules rules)
        {
            void Expect(bool ok,string name){if(!ok)throw new InvalidOperationException("Vitals self-test failed: "+name);}
            void Near(float value,float wanted,float tolerance,string name)=>Expect(Math.Abs(value-wanted)<=tolerance,name+" "+value+" for "+wanted);
            const VesselFlow C=VesselFlow.Closed,O=VesselFlow.Open;VesselFlow[] none={C,C,C,C},one={C,O,C,C};
            PatientVitals Run(VitalsRules r,float minutes,VesselFlow[] state,float step=1,bool steady=false){var p=new PatientVitals(r,4,steady);int n=(int)Math.Round(minutes*60/step);for(int i=0;i<n;i++)p.Tick(step,state);return p;}
            Expect(rules.Valid(),"rules");

            var clean=Run(rules,25,none).Now;Expect(clean.mean==rules.mean&&clean.heartRate==rules.heartRate&&clean.lostMl==0&&clean.level==VitalsLevel.Stable,"clean run stays as it was");
            // The published experiment: 30 % of the blood gone. Kim 2022: mean pressure 64 to 44, heart rate 101 to 101. Diniz 2018: heart rate up 34 to 43 %.
            foreach(bool steady in new[]{false,true})
            {
                var bled=new PatientVitals(rules,4,steady);bled.lost[0]=0.3f*rules.Volume;bled.Tick(600,none);var now=bled.Now;
                Near(now.mean/rules.mean,44f/64,0.005f,"mean pressure at 30 %");Near(now.systolic/rules.systolic,64f/94,0.02f,"systolic pressure at 30 %");Near(now.diastolic/rules.diastolic,37f/52,0.03f,"diastolic pressure at 30 %");
                float rise=now.heartRate/rules.heartRate-1;Expect(steady?rise==0:rise>=0.33f&&rise<=0.44f,"heart rate at 30 %");
            }
            // The design calculation (physiology/sim.py), same rules for a golden of 29.5 kg and a Pharaoh of 22.5 kg.
            var golden=rules;golden.weight=29.5f;var late=Run(golden,7,one);Near(late.Now.mean,55.48f,0.02f,"7 min open, mean");Near(late.Now.heartRate,129.98f,0.02f,"7 min open, heart rate");Near(late.Now.lostMl,701.96f,0.2f,"7 min open, lost");Expect(late.Now.level==VitalsLevel.Danger,"danger");
            float stopped=late.Now.lostMl;for(int s=0;s<900;s++){late.GiveFluid(590f/900);late.Tick(1,none);}Near(late.Now.mean,62.17f,0.02f,"after fluid, mean");Near(late.Now.heartRate,121.50f,0.02f,"after fluid, heart rate");Expect(late.Now.lostMl==stopped&&late.Now.level==VitalsLevel.Caution,"fluid lifts, loss stays");
            var small=rules;small.weight=22.5f;var mixed=Run(small,10,new[]{VesselFlow.Pressed,VesselFlow.Ooze,O,C},1,true);Near(mixed.Now.mean,43.75f,0.02f,"three vessels, mean");Near(mixed.Now.lostMl,790.02f,0.2f,"three vessels, lost");
            Expect(mixed.LostFrom(2)>mixed.LostFrom(0)&&mixed.LostFrom(0)>mixed.LostFrom(1)&&mixed.LostFrom(1)>0&&mixed.LostFrom(3)==0,"loss per vessel");

            var dry=Run(rules,7,one);dry.Tick(300,none);float settled=dry.Now.mean;dry.Tick(900,none);Near(dry.Now.mean,settled,0.01f,"haemostasis alone does not bring the pressure back");Expect(settled<rules.dangerBelow,"late haemostasis leaves danger");
            Expect(Run(rules,2,one).Now.mean>settled,"early haemostasis is better");
            Near(Run(rules,5,one,1f/60).Now.mean,Run(rules,5,one).Now.mean,0.3f,"60 frames per second");Near(Run(rules,5,one,7.5f).Now.mean,Run(rules,5,one).Now.mean,0.3f,"slow frames");
            var held=Run(rules,3,one);float before=held.Now.lostMl;held.Tick(0,one);held.Tick(-1,one);held.Tick(float.NaN,one);held.GiveFluid(-5);held.GiveFluid(float.NaN);Expect(held.Now.lostMl==before&&held.kept==0,"no time, no change");
            var empty=Run(rules,600,new[]{O,O,O,O}).Now;Expect(empty.mean>=0&&empty.lostMl<=rules.Volume+1&&float.IsFinite(empty.mean),"not more than there is");

            // The anaesthetist: the same dose as in the design calculation above, once for each bleeding, never while a vessel bleeds.
            void Care(PatientVitals p,int seconds,VesselFlow[] state,bool bleeding){for(int s=0;s<seconds;s++){p.Anaesthetist(1,bleeding);p.Tick(1,state);}}
            var cared=Run(golden,7,one);cared.Anaesthetist(60,true);Expect(cared.FluidGivenMl==0&&!cared.FluidRunning,"no fluid while a vessel bleeds");Care(cared,450,none,false);Expect(cared.FluidRunning,"fluid runs");
            var half=Load(cared.Save(),golden,4);Expect(half.FluidRunning,"a dose that was running when saved is not announced again");Care(cared,450,none,false);Care(half,450,none,false);Expect(half.Now.mean==cared.Now.mean&&half.FluidGivenMl==cared.FluidGivenMl&&half.LowestMean==cared.LowestMean&&half.DangerSeconds==cared.DangerSeconds,"save in the middle of a dose");
            Near(cared.Now.mean,62.17f,0.05f,"after the anaesthetist's fluid, mean");Near(cared.FluidGivenMl,590,0.1f,"one dose");Care(cared,900,none,false);Near(cared.FluidGivenMl,590,0.1f,"no second dose without new bleeding");Expect(cared.LowestMean<rules.dangerBelow&&cared.DangerSeconds>0&&!cared.FluidRunning,"lowest pressure and time in danger");
            Care(cared,60,one,true);Care(cared,900,none,false);Near(cared.FluidGivenMl,1180,0.2f,"a second dose after new bleeding");
            var little=Run(golden,1,one);Care(little,900,none,false);Expect(little.Now.level==VitalsLevel.Stable&&little.FluidGivenMl==0&&little.DangerSeconds==0,"no fluid after a small loss");
            var older=dry.Save();older.lowestMean=0;Expect(Load(older,rules,4).LowestMean==older.mean,"a save from before the fluid");older.fluidLeftMl=99999;Expect(!Valid(older,rules,4),"more than a dose left is refused");

            var saved=held.Save();var back=Load(saved,rules,4);held.Tick(30,one);back.Tick(30,one);Expect(back.Now.mean==held.Now.mean&&back.Now.heartRate==held.Now.heartRate&&back.LostFrom(1)==held.LostFrom(1),"save round trip");
            Expect(!Valid(null,rules,4)&&!Valid(saved,rules,3)&&!Valid(new SavedVitals{lostMl=new[]{0f,0,0,-1},mean=rules.mean,heartRate=rules.heartRate},rules,4)&&!Valid(new SavedVitals{lostMl=new float[4],mean=float.NaN,heartRate=rules.heartRate},rules,4)&&!Valid(new SavedVitals{lostMl=new float[4],mean=rules.mean,heartRate=999},rules,4),"invalid saves rejected");
            return "clean,published-30-percent,heart-rate-fixed,design-calculation,fluid,anaesthetist,per-vessel,no-return-without-fluid,frame-rate,no-time,volume-limit,save";
        }
    }
}
