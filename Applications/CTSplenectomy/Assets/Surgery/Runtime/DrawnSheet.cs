using System;
using UnityEngine;

namespace DCL.Surgery
{
    // What is drawn of the laid full drape. The settled sheet has one ring of points round the whole drape: close at the window, 47 mm apart at the hem,
    // and its outline read as folded paper (#212 N43). Here every ring has points in between, on a curve through the settled ones, and the window edge has
    // a sewn hem (N48). The settled points stay what they are: contact, unfolding, following the skin and the self-tests read those.
    // Sewn edge of the window (m): width of the turned hem, height of its plies, puckers the seam draws in it, slow waver of the edge over the skin, and how far
    // the seam lies inside the end of the fold; and the width of the hem round the outside of the drape.
    internal readonly struct Hem
    {
        internal readonly float width,thickness,pucker,puckerSpacing,waver,waverSpacing,inset,outer;
        internal Hem(float width,float thickness,float pucker,float puckerSpacing,float waver,float waverSpacing,float inset,float outer)
        {
            if(!(thickness>0)||!(inset>thickness)||!(width>2*inset)||!(outer>2*inset)||!(pucker>=0)||!(pucker<thickness/2)||!(puckerSpacing>0)||!(waver>=0)||!(waverSpacing>0))throw new ArgumentException("Invalid drape hem");
            this.width=width;this.thickness=thickness;this.pucker=pucker;this.puckerSpacing=puckerSpacing;this.waver=waver;this.waverSpacing=waverSpacing;this.inset=inset;this.outer=outer;
        }
    }
    internal sealed class DrawnSheet
    {
        internal const int Split=3; // points per settled gap round a ring
        // The hem across, from the skin outwards: foot and wall of the turned edge, its round top, the body, the seam that ties it down, the end of the
        // fold, its foot, one line of cloth beyond it. High: share of the ply height; the foot goes into the skin, or the gap under
        // the edge showed as black dashes. Loose: share of the puckers; the seam holds the cloth,
        // and the end of the fold beyond it is free: level all round it was a smooth ring like a rubber lip (N594). Its foot never goes under the sheet.
        const int HemRows=9;
        static readonly float[] High={-.6f,.55f,.95f,1,.6f,.9f,.75f,.1f,0},Loose={0,.3f,.8f,1,.2f,.9f,1,.3f,0};
        // The same fold round the outside of the drape, from the plain cloth to the edge (N289). There the cloth hangs, so its plies stand off square to it.
        const int OuterRows=8;
        static readonly float[] OuterHigh={0,.1f,.75f,.9f,.6f,1,.95f,.55f},OuterLoose={0,0,.4f,.6f,.2f,1,.8f,.3f};
        readonly float[] fromEdge;readonly int last,plain; // the last settled line inside that hem; the drawn row after it
        readonly int n,first,columns,rows;readonly float rounding,length;readonly Hem hem;readonly float[] across,outwards,rise,between;readonly Vector3[] points,normals,from;readonly Mesh mesh;readonly Func<float,float,float> skin;
        internal Mesh Mesh=>mesh;
        internal DrawnSheet(int n,Vector3[] laid,Hem hem,float rounding,Func<float,float,float> skin)
        {
            this.skin=skin;this.n=n;this.hem=hem;this.rounding=rounding;columns=(n-1)*Split+1;float width=hem.width,ply=hem.thickness;
            across=new[]{0,0,.4f*ply,(width-hem.inset)/2,width-hem.inset,width-.35f*hem.inset,width,width+.5f*ply,width+2*ply};
            // The first settled line that lies beyond the hem on every thread.
            float shortest=float.PositiveInfinity;for(int c=0;c<n;c++)shortest=Mathf.Min(shortest,Vector3.Distance(laid[c],laid[n+c]));
            first=Mathf.Clamp(Mathf.CeilToInt((width+3*ply+hem.waver)/Mathf.Max(shortest,1e-4f)),1,n-1);
            float outer=hem.outer;fromEdge=new[]{outer+2*ply,outer+.5f*ply,outer,outer-.35f*hem.inset,outer-hem.inset,(outer-hem.inset)/2,.4f*ply,0};
            last=n-1;for(int c=0;c<n;c++){float left=0;int line=n-1;while(line>first&&left<outer+3*ply){left+=Vector3.Distance(laid[line*n+c],laid[(line-1)*n+c]);line--;}last=Mathf.Min(last,line);}
            plain=HemRows+last-first+1;rows=plain+OuterRows+1;
            points=new Vector3[rows*columns];normals=new Vector3[points.Length];from=new Vector3[rows*(n-1)];between=new float[2*(columns-1)];
            // Everything along the edge repeats a whole number of times round the window, so it closes.
            var along=new float[n];for(int c=1;c<n;c++)along[c]=along[c-1]+Vector3.Distance(laid[c-1],laid[c]);length=along[n-1];
            float Wave(float times,float at,float phase)=>Mathf.Sin(2*Mathf.PI*Mathf.Round(times)*at/length+phase);
            outwards=new float[n];rise=new float[columns];float slow=length/hem.waverSpacing,fast=length/hem.puckerSpacing;
            // Only over the skin: outwards the laid cloth rises off the body, and one looked under the edge.
            for(int c=0;c<n;c++)outwards[c]=-hem.waver*(.5f+.3f*Wave(slow,along[c],1.3f)+.2f*Wave(1.7f*slow,along[c],4.1f));
            var round=new float[n];for(int c=1;c<n;c++)round[c]=round[c-1]+Vector3.Distance(laid[(n-1)*n+c-1],laid[(n-1)*n+c]);
            var coords=new Vector2[points.Length];var hems=new Color32[points.Length];var triangles=new int[(rows-1)*(columns-1)*6];int next=0;
            for(int row=0;row<rows;row++)for(int j=0;j<columns;j++)
            {
                // For the seam in the shader: metres along the edge and away from it; red 0 on a hem, 1 on plain cloth and on every other sheet; green 0 on the outer hem. Blue 0 on this sheet: only it gets soiled.
                int c=Mathf.Min(j/Split,n-2);float at=Mathf.Lerp(along[c],along[c+1],(float)(j-c*Split)/Split);coords[row*columns+j]=new Vector2(at,across[Mathf.Min(row,HemRows-1)]);
                if(row>=plain)coords[row*columns+j]=new Vector2(Mathf.Lerp(round[c],round[c+1],(float)(j-c*Split)/Split),(row<rows-1?fromEdge[row-plain]:0)-(hem.outer-hem.width));
                hems[row*columns+j]=new Color32((byte)(row<HemRows-1||row>plain?0:255),(byte)(row>plain?0:255),0,255);
                if(row==0)rise[j]=hem.pucker*(.55f+.45f*Wave(.31f*fast,at,.7f))*Mathf.Sin(2*Mathf.PI*Mathf.Round(fast)*at/length+2.1f*Wave(5,at,0));
                if(row>0&&j>0){int d=(row-1)*columns+j-1;foreach(int corner in new[]{d,d+columns,d+1,d+1,d+columns,d+columns+1})triangles[next++]=corner;}
            }
            mesh=new Mesh{name="Full drape as drawn"};if(points.Length>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;mesh.MarkDynamic();
            Shape(laid);mesh.vertices=points;mesh.normals=normals;mesh.uv=coords;mesh.colors32=hems;mesh.triangles=triangles;mesh.RecalculateBounds();
        }
        // The settled point a line of the drawn sheet starts from on this thread, and the share of the way to the next one.
        void Thread(Vector3[] laid,int row,int c,out int at,out float share)
        {
            if(row==rows-1){at=(n-1)*n+c;share=0;return;}
            if(row>=plain)
            {
                float back=fromEdge[row-plain];
                for(int r=n-1;;r--){float gap=Vector3.Distance(laid[r*n+c],laid[(r-1)*n+c]);if(back<=gap||r==1){at=(r-1)*n+c;share=gap>0?1-Mathf.Clamp01(back/gap):1;return;}back-=gap;}
            }
            if(row>=HemRows){at=(first+row-HemRows)*n+c;share=0;return;}
            float left=across[row]+outwards[c];at=c;share=0;if(left<0){share=left/Vector3.Distance(laid[c],laid[n+c]);return;} // the first piece of the thread, drawn on over the skin
            for(int r=0;r<first;r++){float gap=Vector3.Distance(laid[r*n+c],laid[(r+1)*n+c]);if(left<=gap||r==first-1){at=r*n+c;share=gap>0?Mathf.Clamp01(left/gap):0;return;}left-=gap;}
        }
        void Shape(Vector3[] laid)
        {
            int ring=n-1,all=rows*ring;var on=new Vector3[all];var up=new Vector3[all];
            System.Threading.Tasks.Parallel.For(0,rows,row=>
            {
                for(int c=0;c<ring;c++)
                {
                    Thread(laid,row,c,out int at,out float share);int r=at/n,next=Mathf.Min(r+1,n-1)*n+c;
                    Vector3 Normal(int line){int before=Mathf.Max(line-1,0)*n+c,after=Mathf.Min(line+1,n-1)*n+c;return Vector3.Cross(laid[after]-laid[before],laid[line*n+(c+1)%ring]-laid[line*n+(c+ring-1)%ring]).normalized;}
                    var normal=share>0?Vector3.Lerp(Normal(r),Normal(Mathf.Min(r+1,n-1)),share).normalized:Normal(r);var p=Vector3.LerpUnclamped(laid[at],laid[next],share);
                    on[row*ring+c]=p;up[row*ring+c]=normal;
                }
            });
            // Where the sheet runs over the edge of a quarter drape its threads cross that edge at an angle, and it dips between them: a row of soft
            // dark dents, like soot (N192). Only the shading is averaged, over this length either way, first round the ring and then along the thread.
            if(rounding>0)for(int pass=0;pass<2;pass++)
            {
                bool round=pass==0;Array.Copy(up,from,all);
                System.Threading.Tasks.Parallel.For(HemRows,rows,row=>
                {
                    for(int c=0;c<ring;c++)
                    {
                        int here=row*ring+c;var sum=from[here];
                        for(int way=-1;way<2;way+=2)for(int k=1;k<ring/2;k++)
                        {
                            int line=round?row:row+way*k;if(line<HemRows||line>=rows)break;int other=round?row*ring+((c+way*k)%ring+ring)%ring:line*ring+c;
                            float share=1-Vector3.Distance(on[here],on[other])/rounding;if(share<=0)break;sum+=share*from[other];
                        }
                        up[here]=sum.normalized;
                    }
                });
            }
            System.Threading.Tasks.Parallel.For(0,rows,row=>
            {
                int o=row*ring;
                // Slope of the curve at a settled point; none where the cloth turns a corner there, so the corners of the drape stay.
                Vector3 Slope(int c){var before=on[o+c]-on[o+(c+ring-1)%ring];var after=on[o+(c+1)%ring]-on[o+c];return Vector3.Dot(before,after)>.5f*before.magnitude*after.magnitude?(before+after)/2:Vector3.zero;}
                for(int c=0;c<ring;c++)
                {
                    int d=(c+1)%ring;Vector3 a=on[o+c],b=on[o+d],m=Slope(c),k=Slope(d);bool curved=m!=Vector3.zero&&k!=Vector3.zero;
                    for(int s=0;s<Split;s++)
                    {
                        float t=(float)s/Split,u=t*t,w=u*t;var chord=Vector3.Lerp(a,b,t);var p=chord;
                        // Never below the straight line that was drawn there before: that line is what was laid clear of body and table.
                        if(curved&&s>0){p=a*(2*w-3*u+1)+m*(w-2*u+t)+b*(3*u-2*w)+k*(w-u);p.y=Mathf.Max(p.y,chord.y);}
                        points[row*columns+c*Split+s]=p;normals[row*columns+c*Split+s]=Vector3.Lerp(up[o+c],up[o+d],t).normalized;
                    }
                }
                points[row*columns+columns-1]=points[row*columns];normals[row*columns+columns-1]=normals[row*columns];
            });
            // The hem stands straight up from the laid cloth. Along the normal it went sideways into the body where the cloth climbs from its edge (Pharaoh, open wound).
            for(int row=0;row<HemRows-1;row++)for(int j=0;j<columns;j++)points[row*columns+j].y+=High[row]*hem.thickness+Loose[row]*rise[j];
            // Where the cloth climbs steeply from its edge, the piece drawn on over the skin fell away under it. The inside of the belly is the back of that
            // skin, so the hem stood out of the wall of the open wound (N294). Every row stays its own height above the skin, and the foot ends on it.
            const float footRise=.0001f; // m; a foot in the skin, even 0.2 mm, still showed in the wound as a hairline
            // The skin is only read, and every point writes its own height: side by side, for one after another they took 5 to 10 ms at every step of a pull (N520).
            EvenFoot(footRise);
            System.Threading.Tasks.Parallel.For(0,HemRows-1,row=>{for(int j=0;j<columns;j++){int i=row*columns+j;float y=skin(points[i].x,points[i].z);if(float.IsFinite(y))points[i].y=Mathf.Max(points[i].y,y+(row==0?footRise:High[row]*hem.thickness));}});
            // Between two foot points the skin bulges up past the straight line: there too the foot stays on it.
            System.Threading.Tasks.Parallel.For(0,columns-1,j=>{for(int w=1;w<3;w++){var p=Vector3.Lerp(points[j],points[j+1],w/3f);between[2*j+w-1]=skin(p.x,p.z);}}); // x and z stay; only heights change below
            for(int j=0;j<columns-1;j++)for(int w=1;w<3;w++){var p=Vector3.Lerp(points[j],points[j+1],w/3f);float deep=between[2*j+w-1]+footRise-p.y;if(deep>0){points[j].y+=deep;points[j+1].y+=deep;}} // NaN: no skin there
            BridgeDents(0);BridgeDents(1);
            points[0].y=points[columns-1].y=Mathf.Max(points[0].y,points[columns-1].y); // one place, first and last column
            for(int row=plain;row<rows-1;row++)for(int j=0;j<columns;j++)points[row*columns+j]+=(OuterHigh[row-plain]*hem.thickness+OuterLoose[row-plain]*rise[j])*normals[row*columns+j];
            for(int row=0;row<rows;row=row==HemRows-2?plain+1:row+1)for(int j=0;j<columns;j++)
            {
                int before=Mathf.Max(row-1,0)*columns+j,after=Mathf.Min(row+1,rows-1)*columns+j,left=row*columns+(j==0?columns-2:j-1),right=row*columns+(j==columns-1?1:j+1);
                // In millimetres: Unity calls the product of two such short sides zero, and a surface without a direction is drawn black.
                normals[row*columns+j]=Vector3.Cross(1000*(points[after]-points[before]),1000*(points[right]-points[left])).normalized;
            }
        }
        // With the belly open the laid edge lies up to 6 mm under the flank, which stands almost upright there: lifted straight up, a sideways step of 1 mm
        // became 3 mm of height, and the window ran in short pieces that met at up to 41 degrees (N954). The foot is laid on the skin first, evened along
        // the ring over two hem widths, and put back on the nearest skin. The rows as far as the seam go sideways with it; the seam stays.
        void EvenFoot(float footRise)
        {
            int ring=columns-1,reach=Mathf.Max(1,Mathf.RoundToInt(2*hem.width/(length/ring)));var foot=new Vector3[ring];var lies=new bool[ring];
            System.Threading.Tasks.Parallel.For(0,ring,j=>{foot[j]=points[j];float y=skin(foot[j].x,foot[j].z)+footRise;if(float.IsFinite(y)&&foot[j].y<=y+footRise){foot[j].y=y;lies[j]=true;}});
            System.Threading.Tasks.Parallel.For(0,ring,j=>
            {
                var p=Vector3.zero;for(int k=-reach;k<=reach;k++)p+=(reach+1-Mathf.Abs(k))*foot[((j+k)%ring+ring)%ring];p/=(reach+1)*(reach+1);
                const float step=.0004f; // m, for the slope of the skin
                float y=skin(p.x,p.z),a=(skin(p.x+step,p.z)-y)/step,b=(skin(p.x,p.z+step)-y)/step,steep=1+a*a+b*b;if(!float.IsFinite(steep))return;
                if(lies[j]||p.y<y)for(int pass=0;pass<2;pass++){if(pass>0)y=skin(p.x,p.z);if(!float.IsFinite(y))return;float off=(p.y-y)/steep;p+=new Vector3(off*a,-off,off*b);}
                var move=p-foot[j];move.y=0;for(int row=0;row<4;row++)points[row*columns+j]+=(row<3?1:.5f)*move; // the heights come from the skin afterwards
            });
            for(int row=0;row<4;row++)points[row*columns+ring]=points[row*columns];
        }
        // The edge followed every dent of the skin, 1 mm deep over three points, as a corner of 41 degrees. Cloth lies across a dent: of what is left after the
        // slow run along the ring is taken out, each point gets the mean of the highest near it. So no point sinks, and on a slope none is lifted with it (N954).
        void BridgeDents(int row)
        {
            const int slow=4,near=2;int ring=columns-1,at=row*columns;var left=new float[ring];var high=new float[ring];
            for(int j=0;j<ring;j++){float sum=0;for(int k=-slow;k<=slow;k++)sum+=(slow+1-Mathf.Abs(k))*points[at+(j+k+ring)%ring].y;left[j]=points[at+j].y-sum/((slow+1)*(slow+1));}
            for(int j=0;j<ring;j++){high[j]=left[j];for(int k=-near;k<=near;k++)high[j]=Mathf.Max(high[j],left[(j+k+ring)%ring]);}
            for(int j=0;j<ring;j++){float sum=0;for(int k=-near;k<=near;k++)sum+=(near+1-Mathf.Abs(k))*high[(j+k+ring)%ring];points[at+j].y+=sum/((near+1)*(near+1))-left[j];}
            points[at+ring]=points[at];
        }
        internal void Follow(Vector3[] laid){Shape(laid);mesh.vertices=points;mesh.normals=normals;mesh.RecalculateBounds();}
        // The settled points are on the drawn sheet, and nothing drawn lies under the sheet as it was laid.
        internal void Check(Vector3[] laid)
        {
            Follow(laid);float worst=0;
            for(int j=0;j<columns;j++)if(points[j].y<skin(points[j].x,points[j].z)-1e-5f)throw new InvalidOperationException("The window edge of the drape lies in the skin at "+j);
            for(int i=0;i<normals.Length;i++)if(!(Mathf.Abs(normals[i].sqrMagnitude-1)<.01f))throw new InvalidOperationException("The drawn drape has no direction at "+i);
            for(int j=0;j<columns;j++)if(!(Vector3.Dot(normals[3*columns+j],normals[HemRows*columns+j])>0))throw new InvalidOperationException("The hem of the drape is inside out at "+j);
            for(int row=HemRows;row<rows;row=row==plain-1?rows-1:row+1)for(int c=0;c<n-1;c++)for(int s=0;s<Split;s++)
            {
                int line=row==rows-1?n-1:first+row-HemRows,i=line*n+c;var chord=Vector3.Lerp(laid[i],laid[line*n+(c+1)%(n-1)],(float)s/Split);var p=points[row*columns+c*Split+s];
                if(s==0&&p!=laid[i])throw new InvalidOperationException("The drawn drape leaves settled point "+i);
                if(p.y<chord.y-1e-6f)throw new InvalidOperationException("The drawn drape lies under the laid one at "+i);worst=Mathf.Max(worst,Vector3.Distance(p,chord));
            }
            Debug.Log($"DCL_DRAWN_DRAPE_SELF_TEST PASS points={points.Length} settled={laid.Length} largest-offset={1000*worst:F2} mm hem-rows={HemRows}+{OuterRows} last-line={last} edge={length:F3} m first-line={first}");
        }
    }
}
