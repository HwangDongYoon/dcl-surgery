using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // The removed spleen lies in a pressed steel tray: one sheet with round corners, sloped walls and a rolled rim, and a little blood that ran from it (N51, N80).
    static class SpecimenTray
    {
        const int Corner=8; // points on each round corner
        // One closed row of points: a rectangle with round corners, seen from above, counterclockwise from +x.
        static void Row(List<Vector3> v,Vector3 c,float x,float z,float r,float y)
        {
            for(int q=0;q<4;q++)for(int i=0;i<Corner;i++)
            {
                float a=(q+(float)i/(Corner-1))*Mathf.PI/2;float sx=q==0||q==3?1:-1,sz=q<2?1:-1;
                v.Add(new Vector3(c.x+sx*(x-r)+r*Mathf.Cos(a),y,c.z+sz*(z-r)+r*Mathf.Sin(a)));
            }
        }
        // outer: the space the tray may take. floor: height of the inside. World points.
        public static Mesh Sheet(Bounds outer,float floor,float rim,float corner)
        {
            var v=new List<Vector3>();var t=new List<int>();var c=outer.center;float x=outer.extents.x,z=outer.extents.z,top=outer.max.y,low=outer.min.y,slope=(top-floor)*.35f,bend=rim*.8f;int n=4*Corner;
            void Add(float inset,float y)=>Row(v,c,x-inset,z-inset,Mathf.Max(corner-inset,rim*.2f),y);
            float foot=rim*2+slope; // inset of the lower end of the wall
            // Round bend from the flat floor up into the wall, as a pressed tray has it (by eye). At 1.6 mm it was one pixel wide from the wound and mirrored the lamps as a dotted white line (N872).
            float round=Mathf.Min(.007f,(top-floor)*.4f),lean=Mathf.Atan2(top-rim-floor,slope),from=foot+round*Mathf.Tan(lean/2);
            for(int i=0;i<=8;i++){float a=i*lean/8;Add(from-round*Mathf.Sin(a),floor+round*(1-Mathf.Cos(a)));}
            for(int i=0;i<=8;i++){float a=i*Mathf.PI/8;Add(rim+rim*Mathf.Cos(a),top-rim+rim*Mathf.Sin(a));}          // rolled rim, half a turn outwards
            Add(rim*.5f,top-rim*1.7f);Add(rim*1.6f,top-rim*1.7f);        // the roll closes under the rim
            Add(foot,floor-bend*.2f);Add(foot+bend,low);                 // outside of the wall, down to what it stands on
            int rows=v.Count/n;for(int r=0;r+1<rows;r++)for(int i=0;i<n;i++){int a=r*n+i,b=r*n+(i+1)%n;t.AddRange(new[]{a,b,a+n,b,b+n,a+n});}
            int mid=v.Count;v.Add(new Vector3(c.x,floor,c.z));for(int i=0;i<n;i++)t.AddRange(new[]{mid,(i+1)%n,i});
            return Finish("Specimen tray sheet",v,t);
        }
        // Blood under and beside the organ: a thin pool with a wandering edge, and a few drops. Seeded by position, the same every time.
        public static Mesh Blood(Bounds floor,Bounds organ,float height,float spread,float wander)
        {
            var v=new List<Vector3>();var t=new List<int>();
            void Pool(Vector3 c,float x,float z,float h,float w,int n,float turn=0,bool drop=false)
            {
                int mid=v.Count;v.Add(new Vector3(c.x,floor.max.y+h,c.z));float ct=Mathf.Cos(turn),st=Mathf.Sin(turn);float[] ring={.6f,.86f,.96f,1},level={1,.95f,.6f,.02f};
                // A drop stands up as one dome with a round outline; as a flat plate with a ragged edge it read as a chip of something hard (N527).
                if(drop){ring=new[]{.4f,.72f,.93f,1};level=new[]{.92f,.69f,.37f,.02f};}
                for(int k=0;k<4;k++)for(int i=0;i<n;i++)
                {
                    float a=2*Mathf.PI*i/n,ca=Mathf.Cos(a),sa=Mathf.Sin(a),r=1+w*(2*Mathf.PerlinNoise(1.7f*ca+c.x*90+7.3f,1.7f*sa+c.z*90+3.1f)-1)+.4f*w*(2*Mathf.PerlinNoise(4.1f*ca+19.7f,4.1f*sa+5.9f)-1);r*=ring[k];
                    float px=r*x*ca,pz=r*z*sa;v.Add(new Vector3(Mathf.Clamp(c.x+ct*px-st*pz,floor.min.x,floor.max.x),floor.max.y+h*level[k],Mathf.Clamp(c.z+st*px+ct*pz,floor.min.z,floor.max.z)));
                }
                for(int i=0;i<n;i++)t.AddRange(new[]{mid,mid+1+(i+1)%n,mid+1+i});
                for(int k=0;k<3;k++)for(int i=0;i<n;i++){int a=mid+1+k*n+i,b=mid+1+k*n+(i+1)%n;t.AddRange(new[]{a,b,a+n,b,b+n,a+n});}
            }
            Pool(organ.center,organ.extents.x*spread,organ.extents.z*spread,height,wander,72);
            var random=new System.Random(29);float R()=>(float)random.NextDouble();
// Drops lie on the free floor only: beside the pool and clear of the walls. They flew off the organ as it was laid down, so they are
            // drawn out away from it, many small ones to a few large, some with a splash of their own behind them; round dots of one size read as stamped (N312).
            for(int i=0,left=12;i<400&&left>0;i++)
            {
                float x=floor.center.x+floor.extents.x*(1.8f*R()-.9f),z=floor.center.z+floor.extents.z*(1.8f*R()-.9f),size=R(),s=organ.extents.x*(.014f+.07f*size*size),dx=(x-organ.center.x)/organ.extents.x,dz=(z-organ.center.z)/organ.extents.z,far=dx*dx+dz*dz;
                if(far<1.5f*spread*spread||far>2.6f||R()<.5f*(far-1.2f))continue;
                float away=Mathf.Atan2(dz/organ.extents.z,dx/organ.extents.x)+.5f*(R()-.5f),draw=1+1.3f*R();Pool(new Vector3(x,0,z),s*(1+.4f*(draw-1)),s,Mathf.Min(1.6f*height,.35f*s),.12f,28,away,true);left--;
                if(R()<.45f){float gap=s*(draw+1+1.5f*R()),q=s*(.2f+.2f*R());x+=gap*Mathf.Cos(away);z+=gap*Mathf.Sin(away);if(x>floor.min.x+q&&x<floor.max.x-q&&z>floor.min.z+q&&z<floor.max.z-q)Pool(new Vector3(x,0,z),q*1.25f,q,Mathf.Min(1.6f*height,.35f*q),.08f,18,away,true);}
            }
            return Finish("Specimen blood",v,t);
        }
        // The thin red wet the organ left where it was laid down and shifted: a sheet just over the floor with a texture of its own, streaked along the organ (N312).
        public static (Mesh sheet,Texture2D wet) Film(Bounds floor,Bounds organ,float height)
        {
            const int nx=256,nz=128;var px=new Color32[nx*nz];
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
            {
                float u=(i+.5f)/nx,w=(k+.5f)/nz,x=Mathf.Lerp(floor.min.x,floor.max.x,u),z=Mathf.Lerp(floor.min.z,floor.max.z,w),dx=(x-organ.center.x)/organ.extents.x,dz=(z-organ.center.z)/organ.extents.z;
                float reach=Mathf.PerlinNoise(x*38+4.3f,z*38+8.1f)+.35f*Mathf.PerlinNoise(x*130+1.9f,z*130+2.7f),along=organ.extents.x>organ.extents.z?x:z,across=organ.extents.x>organ.extents.z?z:x,streak=Mathf.PerlinNoise(along*22+6.1f,across*110+3.3f);
                float d=Mathf.Sqrt(dx*dx+dz*dz)-.75f*(reach-.6f),rim=Mathf.Clamp01(12*Mathf.Min(u,1-u))*Mathf.Clamp01(7*Mathf.Min(w,1-w));
                // Where the organ was set down first and drawn to its place: long broken streaks beside it, on the side it was cut from (N853).
                float sx=dx+.45f,sz=dz-.12f,drag=Mathf.SmoothStep(1,0,(Mathf.Sqrt(sx*sx+sz*sz)-.45f*(reach-.6f)-.85f)/.5f)*Mathf.SmoothStep(0,1,(streak+.5f*reach-.7f)/.2f);
                // A thin wet sheet has an edge, and dries a little darker along it; faded out over centimetres it looked sprayed on (N959).
                float edge=(1.02f-d)/.09f,line=Mathf.Exp(-.5f*(edge-1.2f)*(edge-1.2f)),wet=Mathf.Max(Mathf.SmoothStep(0,1,edge)*(.3f+.26f*streak)+.16f*line*Mathf.Clamp01(edge),.38f*drag);
                byte deep=(byte)(255*Mathf.Lerp(1,.75f,Mathf.SmoothStep(0,1,(wet-.35f)/.5f))); // thin blood on steel is red, a thicker layer darker
                px[k*nx+i]=new Color32(deep,deep,deep,(byte)(255*rim*wet));
            }
            var tex=new Texture2D(nx,nz,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,name="Specimen blood film"};tex.SetPixels32(px);tex.Apply(true,true);
            float y=floor.max.y+height;var mesh=Finish("Specimen blood film",new List<Vector3>{new(floor.min.x,y,floor.min.z),new(floor.max.x,y,floor.min.z),new(floor.min.x,y,floor.max.z),new(floor.max.x,y,floor.max.z)},new List<int>{0,2,1,1,2,3});
            mesh.uv=new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(0,1),new Vector2(1,1)};return (mesh,tex);
        }
        // Round lumps of fat, the larger ones carrying smaller: 1 on the crown of a lump, 0 in the creases between them. Metres along and across the fringe.
        static float Lobes(float x,float y)
        {
            static float Lump(float x,float y,float size)
            {
                x/=size;y/=size;int cx=Mathf.FloorToInt(x),cy=Mathf.FloorToInt(y);float near=9,next=9;
                for(int i=-1;i<2;i++)for(int j=-1;j<2;j++)
                {
                    float px=cx+i+.5f+.8f*(Mathf.PerlinNoise((cx+i)*.73f+11.3f,(cy+j)*.61f+4.7f)-.5f)*1.6f,py=cy+j+.5f+.8f*(Mathf.PerlinNoise((cx+i)*.57f+2.1f,(cy+j)*.79f+17.9f)-.5f)*1.6f,d=(px-x)*(px-x)+(py-y)*(py-y);
                    if(d<near){next=near;near=d;}else if(d<next)next=d;
                }
                return Mathf.SmoothStep(0,1,1.6f*(Mathf.Sqrt(next)-Mathf.Sqrt(near)));
            }
            return .68f*Lump(x,y,.0062f)+.32f*Lump(x+.031f,y,.0027f);
        }
        // What came out with the organ (N427): a ragged fringe of the hilar fat along the edge the vessels entered at, from the capsule down to the tray.
        // hilum: points on that edge, one per station, in order along the organ. The fringe leaves the organ towards -x. stumps: z of each cut vessel at the organ and
        // at its open end. The fat closes round the vessel until near the rim and is stained where it bled; as even ribs without blood it read as candle wax (N957, N958).
        public static (Mesh mesh,Texture2D skin) HilarFat(Vector3[] hilum,float floor,float width,Vector2[] stumps,float stumpRadius,Color fat,Color tissue,Color blood)
        {
            const int across=24,texels=64;var v=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();int n=hilum.Length,wide=2*n;var px=new Color[wide*texels];
            float Stump(float z,float s){float best=0;foreach(var q in stumps){float d=(z-Mathf.Lerp(q.x,q.y,s))/stumpRadius;best=Mathf.Max(best,Mathf.Exp(-.3f*d*d));}return best;}
            // Toward both ends the fringe thins out over a third of its length, unevenly, and slips under the organ; with full height to the last station it ended as a cut slab (N687). Round a vessel it stays full.
            float Ends(int i)=>Mathf.Max(Mathf.SmoothStep(0,1,3*Mathf.Min(i,n-1-i)/(n-1f)*(.75f+.5f*Mathf.PerlinNoise(hilum[i].z*300,5.2f))),.85f*Stump(hilum[i].z,.35f));
            float Reach(int i)=>width*Ends(i)*Mathf.Max((.5f+.55f*Mathf.PerlinNoise(hilum[i].z*75+3.7f,2.1f))*(.8f+.4f*Lobes(hilum[i].z,.0171f)),.8f*Stump(hilum[i].z,.5f));
            var end=new float[n];var reach=new float[n];for(int i=0;i<n;i++){end[i]=Ends(i);reach[i]=Reach(i);}
            // The section of the fringe: over the edge of the organ and down to the tray. s runs by its length, so lumps and stains are not drawn out where it falls steeply.
            Vector2 Section(int i,float u){var h=hilum[i];return new Vector2(h.x+width*.6f*(1-end[i])+width*.25f*(1-u)-reach[i]*u,Mathf.Lerp(h.y,floor,Mathf.Pow(u,2.4f)));}
            const int fine=48;var at=new Vector2[fine+1];var run=new float[fine+1];var length=new float[n];
            for(int i=0;i<n;i++)
            {
                float z=hilum[i].z,ends=end[i];for(int k=0;k<=fine;k++){at[k]=Section(i,(float)k/fine);run[k]=k==0?0:run[k-1]+(at[k]-at[k-1]).magnitude;}length[i]=run[fine];
                for(int k=0,j=0;k<=across;k++)
                {
                    float s=(float)k/across,want=s*run[fine];while(j<fine-1&&run[j+1]<want)j++;var p=Vector2.Lerp(at[j],at[j+1],(want-run[j])/Mathf.Max(run[j+1]-run[j],1e-7f));var along=(at[j+1]-at[j]).normalized;
                    float lump=width*.2f*ends*(Lobes(z,want)-.5f)*Mathf.SmoothStep(0,1,s/.45f)*Mathf.SmoothStep(0,1,(1-s)/.12f)+.85f*stumpRadius*Stump(z,s)*Mathf.SmoothStep(0,1,(s-.1f)/.35f)*Mathf.SmoothStep(1,0,(s-.6f)/.25f);
                    p+=lump*new Vector2(along.y,-along.x);v.Add(new Vector3(p.x,Mathf.Max(p.y,floor),z));uv.Add(new Vector2((i+.5f)/n,(s*(texels-1)+.5f)/texels));
                    if(i>0&&k>0){int a=v.Count-1,b=a-1,c=a-across-1,d=c-1;t.AddRange(new[]{d,c,b,c,a,b});}
                }
            }
            // On all cores: one alone took 36 ms at the start.
            System.Threading.Tasks.Parallel.For(0,wide,i=>{for(int k=0;k<texels;k++)
            {
                float where=Mathf.Clamp((i+.5f)/2-.5f,0,n-1),s=k/(texels-1f);int l=(int)where,r=Mathf.Min(l+1,n-1);float z=Mathf.Lerp(hilum[l].z,hilum[r].z,where-l),y=s*Mathf.Lerp(length[l],length[r],where-l),lobe=Lobes(z,y);
                float patch=Mathf.PerlinNoise(z*110+7.9f,y*110+1.3f)+.4f*Mathf.PerlinNoise(z*420+3.1f,y*420+9.7f)-.7f;
                var c=Color.Lerp(tissue,fat,Mathf.SmoothStep(.1f,.95f,1.7f*lobe))*(.94f+.12f*Mathf.PerlinNoise(z*900+1.1f,y*900+6.1f));
                // Blood stands in the creases, along the rim that lies in it and round each cut vessel; where it is thin the fat shows red through it.
                float wet=Mathf.Max(Mathf.SmoothStep(0,1,(patch-.12f)/.3f)*.5f,Mathf.Max(Mathf.SmoothStep(0,1,(s-.86f+.5f*patch)/.22f)*.8f,Mathf.SmoothStep(0,1,(Stump(z,s)+.6f*patch-.5f)/.4f)*.7f));
                wet=Mathf.Clamp01(wet*(1.3f-.7f*lobe));var red=Color.Lerp(blood*2.7f,blood*1.5f,wet*wet);c=Color.Lerp(c,red,.9f*wet);c.a=1;px[k*wide+i]=c;
            }});
            var skin=new Texture2D(wide,texels,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,name="Specimen hilar fat"};skin.SetPixels(px);skin.Apply(true,true);
            var m=Finish("Specimen hilar fat",v,t);m.SetUVs(0,uv);
            // The lumps stay in the outline and the colour; their light runs softer over them: with a facing of its own at every point the lamp stood on the fringe as grains of salt (N983).
            var facing=m.normals;for(int pass=0;pass<24;pass++){var was=(Vector3[])facing.Clone();for(int i=0;i<n;i++)for(int k=0;k<=across;k++){int a=i*(across+1)+k;facing[a]=(2*was[a]+was[i>0?a-across-1:a]+was[i<n-1?a+across+1:a]+was[k>0?a-1:a]+was[k<across?a+1:a]).normalized;}}m.normals=facing;
            float up=0;foreach(var q in facing)up+=q.y;if(!(up>0))throw new System.InvalidOperationException("Hilar fat faces the tray");return (m,skin);
        }
        static Mesh Finish(string name,List<Vector3> v,List<int> t)
        {var m=new Mesh{name=name};m.SetVertices(v);m.SetTriangles(t,0);m.RecalculateNormals();m.RecalculateBounds();return m;}
    }
}
