using System;
using UnityEngine;

namespace DCL.Surgery
{
    // A reusable swept-path record. Settings are supplied by SurgeryWorld's guarded registry.
    // Indices describe rendering samples, not clinical areas or anatomy measurements.
    public sealed class SweptPath
    {
        public readonly Vector2[] Points;
        public readonly bool[] Covered;
        readonly float radius;
        // Ordered paths only advance from the last covered station outward (centre-to-periphery prep).
        readonly bool ordered;
        public int Count { get; private set; }
        public float Progress => (float)Count/Covered.Length;
        public bool Complete => Count==Covered.Length;
        public SweptPath(Vector2[] points,float brushRadius,bool orderedPath=false){Points=points;Covered=new bool[points.Length];radius=brushRadius;ordered=orderedPath;}
        public bool Sweep(Vector2 a,Vector2 b)
        {
            bool changed=false;var delta=b-a;float length=delta.sqrMagnitude;
            for(int i=0;i<Points.Length;i++)
            {
                if(Covered[i])continue;
                if(ordered&&i>0&&!Covered[i-1])break;
                float t=length==0?0:Mathf.Clamp01(Vector2.Dot(Points[i]-a,delta)/length);
                if((Points[i]-(a+delta*t)).sqrMagnitude<=radius*radius){Covered[i]=true;Count++;changed=true;}
            }
            return changed;
        }
        public void Fill(){for(int i=0;i<Covered.Length;i++)Covered[i]=true;Count=Covered.Length;}
        public void Clear(){Array.Clear(Covered,0,Covered.Length);Count=0;}
        public int[] Capture(){var result=new int[Count];int n=0;for(int i=0;i<Covered.Length;i++)if(Covered[i])result[n++]=i;return result;}
        public bool Valid(int[] indices){if(indices==null)return false;var seen=new bool[Covered.Length];foreach(int index in indices){if(index<0||index>=seen.Length||seen[index])return false;seen[index]=true;}return true;}
        public void Restore(int[] indices){Clear();foreach(int index in indices){Covered[index]=true;Count++;}}
    }
    public sealed class ProcedureInteraction
    {
        // Lecture skin prep: three sets of antiseptic plus rinse, so six swept passes.
        public const int PrepPasses=6,LegacyPrepPasses=4;
        public readonly SweptPath[] Prep=new SweptPath[PrepPasses],Incision=new SweptPath[4];
        // Stage 4 actions: four quarter drapes, four towel clamps at the overlapping corners, then the fenestrated full drape.
        public readonly float[] Drapes=new float[9];
        public readonly Vector2 PrepExtent;
        public readonly float BrushRadius;
        public readonly bool[][] PrepPaint=new bool[PrepPasses][];
        public readonly int PaintResolution;
        // Lecture (surgery lecture v10 17:07): wipe along the incision line at least 10 times before the target pattern.
        public const int LineWipes=10;
        // Each pass first wipes the incision line LineWipes times, alternating head-to-tail and tail-to-head, then spirals out from the centre.
        // LineStations counts the whole line part; SingleWipeStations is the one head-to-tail wipe that version 8 saves recorded.
        public readonly int LineStations,SingleWipeStations;
        // Normalized radial travel per prep pass; returning toward the centre is recorded, not gated.
        readonly float[] prepInward=new float[PrepPasses],prepRadialTravel=new float[PrepPasses];
        public float InwardShare(int pass)=>prepRadialTravel[pass]>0?prepInward[pass]/prepRadialTravel[pass]:0;
        public ProcedureInteraction(int spiralSamples,float turns,Vector2 prepExtent,float brushRadius,int incisionSamples,float halfLength,float incisionRadius,int paintResolution)
        {
            PrepExtent=prepExtent;BrushRadius=brushRadius;PaintResolution=paintResolution;
            var cut=new Vector2[incisionSamples];for(int i=0;i<cut.Length;i++)cut[i]=new Vector2(0,Mathf.Lerp(halfLength,-halfLength,(float)i/(cut.Length-1)));
            SingleWipeStations=cut.Length;LineStations=cut.Length*LineWipes;var spiral=new Vector2[LineStations+spiralSamples];
            for(int wipe=0;wipe<LineWipes;wipe++)for(int i=0;i<cut.Length;i++)spiral[wipe*cut.Length+i]=cut[wipe%2==0?i:cut.Length-1-i];
            for(int i=0;i<spiralSamples;i++){float t=(float)i/(spiralSamples-1),angle=t*turns*2*Mathf.PI;spiral[LineStations+i]=new Vector2(Mathf.Sin(angle)*t*prepExtent.x,Mathf.Cos(angle)*t*prepExtent.y);}
            for(int pass=0;pass<PrepPasses;pass++){Prep[pass]=new SweptPath(spiral,brushRadius,true);PrepPaint[pass]=new bool[paintResolution*paintResolution];}
            for(int layer=0;layer<Incision.Length;layer++)Incision[layer]=new SweptPath(cut,incisionRadius);
        }
        public void Paint(int pass,Vector2 a,Vector2 b)
        {
            float ra=new Vector2(a.x/PrepExtent.x,a.y/PrepExtent.y).magnitude,rb=new Vector2(b.x/PrepExtent.x,b.y/PrepExtent.y).magnitude;
            if(Prep[pass].Count>LineStations){prepRadialTravel[pass]+=Mathf.Abs(rb-ra);if(rb<ra)prepInward[pass]+=ra-rb;}
            var delta=b-a;float length=delta.sqrMagnitude;
            // Only the cells the brush can reach on this stretch: a walk over the whole map took 0.8 ms for each mouse point.
            int Cell(float at,float extent)=>Mathf.Clamp(Mathf.FloorToInt((at/extent+1)/2*(PaintResolution-1)),0,PaintResolution-1);
            int x0=Cell(Mathf.Min(a.x,b.x)-BrushRadius,PrepExtent.x),x1=Mathf.Min(Cell(Mathf.Max(a.x,b.x)+BrushRadius,PrepExtent.x)+1,PaintResolution-1);
            int y0=Cell(Mathf.Min(a.y,b.y)-BrushRadius,PrepExtent.y),y1=Mathf.Min(Cell(Mathf.Max(a.y,b.y)+BrushRadius,PrepExtent.y)+1,PaintResolution-1);
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
            {int index=y*PaintResolution+x;if(PrepPaint[pass][index])continue;var p=new Vector2(((float)x/(PaintResolution-1)*2-1)*PrepExtent.x,((float)y/(PaintResolution-1)*2-1)*PrepExtent.y);float t=length==0?0:Mathf.Clamp01(Vector2.Dot(p-a,delta)/length);if((p-(a+delta*t)).sqrMagnitude<=BrushRadius*BrushRadius)PrepPaint[pass][index]=true;}
        }
        // Strokes across the field and past its edge against a walk over the whole map.
        internal void CheckPaintForTest()
        {
            for(int n=0;n<40;n++)
            {
                Vector2 At(int k)=>new Vector2(Mathf.Sin(k*2.4f)*1.2f*PrepExtent.x,Mathf.Cos(k*3.7f)*1.2f*PrepExtent.y);Vector2 a=At(n),b=n%5==0?a:Vector2.Lerp(a,At(n+1),n%3==0?1:.05f),d=b-a;
                var test=new ProcedureInteraction(2,1,PrepExtent,BrushRadius,2,1,1,PaintResolution);test.Paint(0,a,b);
                for(int i=0;i<test.PrepPaint[0].Length;i++)
                {
                    var p=new Vector2(((float)(i%PaintResolution)/(PaintResolution-1)*2-1)*PrepExtent.x,((float)(i/PaintResolution)/(PaintResolution-1)*2-1)*PrepExtent.y);float t=d.sqrMagnitude==0?0:Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);
                    if((p-(a+d*t)).sqrMagnitude<=BrushRadius*BrushRadius!=test.PrepPaint[0][i])throw new InvalidOperationException("Painted skin differs from the whole map at cell "+i+" of stroke "+n);
                }
            }
        }
        public void Clear(){foreach(var p in Prep)p.Clear();foreach(var p in Incision)p.Clear();foreach(var p in PrepPaint)Array.Clear(p,0,p.Length);Array.Clear(Drapes,0,Drapes.Length);Array.Clear(prepInward,0,PrepPasses);Array.Clear(prepRadialTravel,0,PrepPasses);}
        public void FillStage(int stage){if(stage==3){foreach(var p in Prep)p.Fill();foreach(var p in PrepPaint)for(int i=0;i<p.Length;i++)p[i]=true;}if(stage==5)foreach(var p in Incision)p.Fill();if(stage==4)for(int i=0;i<Drapes.Length;i++)Drapes[i]=1;}
        public float CutDepth(int index){float result=0;for(int layer=0;layer<Incision.Length;layer++)if(Incision[layer].Covered[index])result=(float)(layer+1)/Incision.Length;return result;}
    }
}
