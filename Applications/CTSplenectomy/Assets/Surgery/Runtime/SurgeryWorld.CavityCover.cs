using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Cavity depth review (user decision 2026-11-19, "A와 C 진행"): a probe of H103 found the stage-6 omental veil covering three
    // quarters of the wound as a near-flat sheet 22 mm under the skin (sd 6 mm), hiding the organ relief, so the opened abdomen read
    // as a plate. A: the omentum displays lie on the stomach and bowel tops instead of at a fixed depth under the skin.
    // C: they darken with depth like the organs (OperativeSurface's organ.cavity_shade over organ.cavity_depth below _Window.z).
    // Display geometry, not measured anatomy; clinicalValidation=false.
    public sealed partial class SurgeryWorld
    {
        // Height the omentum lies at over (x, world z): the given level, lowered onto the highest top of the given organs (default stomach
        // and bowel, which the omentum lies on; the peritoneum also covers the liver) within
        // omentum.cover_reach plus omentum.cover_gap, on an omentum.cover_cell grid smoothed by omentum.cover_blur_passes box passes.
        // The reach makes the sheet bridge the gaps between loops instead of dropping into them; the result is never above the level.
        // Where no organ lies within the reach the sheet stays at the given level; with bridge it runs on from its neighbours instead: beside a gap between two
        // loops it otherwise rose to the level like a tent with straight ridges (N266).
        Func<float,float,float> OmentumCover(Func<float,float,float> level,float xMin,float xMax,float zMin,float zMax,params string[] organs)=>OmentumCover(false,level,xMin,xMax,zMin,zMax,organs);
        Func<float,float,float> OmentumCover(bool bridge,Func<float,float,float> level,float xMin,float xMax,float zMin,float zMax,params string[] organs)
        {
            float cell=F("omentum.cover_cell","m"),reach=F("omentum.cover_reach","m"),gap=F("omentum.cover_gap","m");int passes=(int)F("omentum.cover_blur_passes","count");
            if(!(cell>0)||!(reach>=0)||!(gap>=0)||passes<0||!(xMax>xMin)||!(zMax>zMin))throw new ArgumentException("Invalid omentum cover");
            var top=new Dictionary<(int,int),float>();
            foreach(var id in organs.Length>0?organs:new[]{"stomach","bowel"})
            {
                var f=referenceOrgans[id].GetComponent<MeshFilter>();
                foreach(var p in f.sharedMesh.vertices){var w=f.transform.TransformPoint(p);var key=(Mathf.RoundToInt(w.x/cell),Mathf.RoundToInt(w.z/cell));top[key]=top.TryGetValue(key,out float y)?Mathf.Max(y,w.y):w.y;}
            }
            int r=Mathf.CeilToInt(reach/cell),nx=Mathf.CeilToInt((xMax-xMin)/cell)+1,nz=Mathf.CeilToInt((zMax-zMin)/cell)+1;var g=new float[nx*nz];var next=new float[g.Length];
            // The highest top within the reach makes flat steps with cliffs between two loops, which two passes left standing as sharp folds (N266).
            if(bridge)passes*=4;
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
            {
                float x=xMin+i*cell,z=zMin+k*cell,y=level(x,z),t=float.NegativeInfinity;int cx=Mathf.RoundToInt(x/cell),cz=Mathf.RoundToInt(z/cell);
                for(int dz=-r;dz<=r;dz++)for(int dx=-r;dx<=r;dx++)if(dx*dx+dz*dz<=r*r&&top.TryGetValue((cx+dx,cz+dz),out float h))t=Mathf.Max(t,h);
                g[k*nx+i]=float.IsFinite(t)?Mathf.Min(y,t+gap):bridge?float.NaN:y;
            }
            for(bool open=bridge;open;)
            {
                open=false;Array.Copy(g,next,g.Length);bool any=false;
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
                {
                    if(!float.IsNaN(g[k*nx+i]))continue;float sum=0;int c=0;
                    for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int a=i+dx,b=k+dz;if(a<0||a>=nx||b<0||b>=nz||float.IsNaN(g[b*nx+a]))continue;sum+=g[b*nx+a];c++;}
                    if(c>0){next[k*nx+i]=sum/c;any=true;}else open=true;
                }
                (g,next)=(next,g);if(!any&&open)throw new InvalidOperationException("No organ under the omentum");
            }
            for(int pass=0;pass<passes;pass++)
            {
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float sum=0;int c=0;for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int a=i+dx,b=k+dz;if(a<0||a>=nx||b<0||b>=nz)continue;sum+=g[b*nx+a];c++;}next[k*nx+i]=sum/c;}
                var swap=g;g=next;next=swap;
            }
            // Quadratic B-spline over 3x3 cells: with a linear blend the sheet bent at every cell border, and the vessels on it with it.
            return (x,z)=>
            {
                float fx=Mathf.Clamp((x-xMin)/cell,0,nx-1),fz=Mathf.Clamp((z-zMin)/cell,0,nz-1),sum=0;int i=Mathf.RoundToInt(fx),k=Mathf.RoundToInt(fz);fx-=i;fz-=k;
                for(int b=-1;b<=1;b++)for(int a=-1;a<=1;a++)sum+=Spline(fx,a)*Spline(fz,b)*g[Mathf.Clamp(k+b,0,nz-1)*nx+Mathf.Clamp(i+a,0,nx-1)];
                return Mathf.Min(level(x,z),sum);
            };
            static float Spline(float t,int at)=>at==0?.75f-t*t:.5f*(.5f+at*t)*(.5f+at*t);
        }
        // The parietal peritoneum lines the abdominal wall, so the film ends in the peritoneum of the cut wall, whatever the organs below do:
        // on the organs alone it hung under the wall and left a dark slit. It rises there evenly from the middle of the opening, as a
        // stretched membrane (a rise over the rim alone, cavity.rim_blend, stood so steep that the lamp left it dark), and reaches the
        // level one film column early, so that the straight piece between two columns does not hang under the wall.
        Func<float,float,float> FilmMeetsWall(Func<float,float,float> cover,float filmHalf,float centreZ)
        {
            if(!existing.Available)return cover;
            float half=F("cut.half_width","m")*F("cut.retraction","ratio"),length=F("cut.half_length","m"),bevel=4*F("layer.bevel","m"),below=(3+F("layer.muscle_end","ratio"))*F("layer.depth_step","m"),column=2f/((int)F("peritoneum.cover_columns","count")-1);
            return (x,z)=>
            {
                float y=cover(x,z),along=z-centreZ,open=WoundOutline.HalfWidth(along,half,length)-bevel-column*WoundOutline.HalfWidth(along,filmHalf,length);
                return Mathf.Max(y,Mathf.Lerp(existing.PatientHeight(x,z)-below*(Mathf.Abs(along)<length?Mathf.Max(.2f,WoundOutline.TipDepth(along,length)):1),y,open>0?Mathf.SmoothStep(0,1,1-Mathf.Abs(x)/open):0));
            };
        }
        // Test: the least height of the film as drawn over the lower border of the cut wall, along both cut faces (m; negative = a slit under the wall).
        internal float FilmAboveWallForTest()
        {
            var rows=procedureVisuals.PeritoneumRowsForTest(out int columns);float least=float.PositiveInfinity,half=F("cut.half_width","m")*F("cut.retraction","ratio"),length=F("cut.half_length","m"),bevel=4*F("layer.bevel","m"),wall=4*F("layer.depth_step","m"),middle=existing.Available?existing.FieldZ:0;
            for(int row=0;row<rows.Length;row+=columns)
            {
                float z=rows[row].z,edge=WoundOutline.HalfWidth(z-middle,half,length)-bevel;if(edge<=0)continue;
                foreach(float x in new[]{-edge,edge})for(int i=row;i<row+columns-1;i++)if(rows[i].x<=x&&rows[i+1].x>=x)least=Mathf.Min(least,Mathf.Lerp(rows[i].y,rows[i+1].y,Mathf.InverseLerp(rows[i].x,rows[i+1].x,x))-existing.PatientHeight(x,z)+wall);
            }
            return least;
        }
        // Test: how far the liver, stomach or bowel stands above the peritoneal film within the cut width at rest (m; negative = below it).
        Func<float,float,float> filmHeightForTest;
        internal float OrganAboveFilmForTest(out string organ)=>OrganAbove(filmHeightForTest,_=>F("cut.half_width","m"),out organ);
        // Test: how far they stand above the lower border of the drawn abdominal wall (four layer steps under the skin) within the retracted opening,
        // measured between the lower edges of the two cut faces.
        // Test: the wound as drawn and the subcutis thread in it, to compare two moments. Worst difference of an edge distance, a border height and a thread point (m).
        internal (List<Vector2> levels,List<Vector3> thread) WoundForTest()=>(procedureVisuals.WoundLevelsForTest(),subcutisClosure.TiedPointsForTest());
        internal static (float width,float height,float thread) WoundDifference((List<Vector2> levels,List<Vector3> thread) a,(List<Vector2> levels,List<Vector3> thread) b)
        {
            float width=0,height=0,thread=a.thread.Count==b.thread.Count&&a.thread.Count>0?0:float.PositiveInfinity;
            for(int i=0;i<a.levels.Count;i++){width=Mathf.Max(width,Mathf.Abs(a.levels[i].x-b.levels[i].x));height=Mathf.Max(height,Mathf.Abs(a.levels[i].y-b.levels[i].y));}
            for(int i=0;i<a.thread.Count&&!float.IsPositiveInfinity(thread);i++)thread=Mathf.Max(thread,Vector3.Distance(a.thread[i],b.thread[i]));
            return (width,height,thread);
        }
        internal float[] DrawnWallForTest()=>procedureVisuals.DrawnWallForTest(F("layer.muscle_end","ratio"));
        internal float OrganAboveWallForTest(out string organ)
        {
            float wall=4*F("layer.depth_step","m"),width=F("cut.half_width","m")*F("cut.retraction","ratio"),length=F("cut.half_length","m"),bevel=4*F("layer.bevel","m");
            return OrganAbove((x,z)=>existing.PatientHeight(x,z)-wall,z=>WoundOutline.HalfWidth(z,width,length)-bevel,out organ);
        }
        float OrganAbove(Func<float,float,float> level,Func<float,float> halfWidth,out string organ)
        {
            float worst=float.NegativeInfinity,length=F("cut.half_length","m"),middle=existing.Available?existing.FieldZ:0;organ="";
            foreach(var id in new[]{"liver","stomach","bowel"})
            {
                var f=referenceOrgans[id].GetComponent<MeshFilter>();
                foreach(var p in f.sharedMesh.vertices){var w=f.transform.TransformPoint(p);if(Mathf.Abs(w.z-middle)>length||Mathf.Abs(w.x)>halfWidth(w.z-middle))continue;float d=w.y-level(w.x,w.z);if(d>worst){worst=d;organ=id;}}
            }
            return worst;
        }
        // 1 where the omentum over the bowel may show at (x, world z), 0 where the liver is the top organ, with a smooth ramp outside the
        // liver. Tops are compared on the omentum.cover_cell grid; one cell of growth closes the gaps between liver vertices
        // and keeps the ramp off the liver, and the neighbouring stomach keeps its drape.
        Func<float,float,float> LiverClear(float xMin,float xMax,float zMin,float zMax,bool overStomach=false)
        {
            float cell=F("omentum.cover_cell","m");int nx=Mathf.CeilToInt((xMax-xMin)/cell)+1,nz=Mathf.CeilToInt((zMax-zMin)/cell)+1;
            float[] Top(string id)
            {
                var top=new float[nx*nz];Array.Fill(top,float.NegativeInfinity);var f=referenceOrgans[id].GetComponent<MeshFilter>();var toWorld=f.transform.localToWorldMatrix;
                foreach(var p in f.sharedMesh.vertices){var w=toWorld.MultiplyPoint3x4(p);int i=Mathf.RoundToInt((w.x-xMin)/cell),k=Mathf.RoundToInt((w.z-zMin)/cell);if(i>=0&&i<nx&&k>=0&&k<nz)top[k*nx+i]=Mathf.Max(top[k*nx+i],w.y);}
                return top;
            }
            var liver=Top("liver");var bowel=Top("bowel");if(overStomach){var stomach=Top("stomach");for(int i=0;i<bowel.Length;i++)bowel[i]=Mathf.Max(bowel[i],stomach[i]);}var g=new float[nx*nz];Array.Fill(g,1f);
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)if(liver[k*nx+i]>bowel[k*nx+i])
                for(int b=Mathf.Max(0,k-1);b<=Mathf.Min(nz-1,k+1);b++)for(int a=Mathf.Max(0,i-1);a<=Mathf.Min(nx-1,i+1);a++)g[b*nx+a]=0;
            var soft=new float[g.Length];
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float sum=0;int c=0;for(int b=Mathf.Max(0,k-1);b<=Mathf.Min(nz-1,k+1);b++)for(int a=Mathf.Max(0,i-1);a<=Mathf.Min(nx-1,i+1);a++){sum+=g[b*nx+a];c++;}soft[k*nx+i]=sum/c;}
            g=soft;
            return (x,z)=>
            {
                float fx=Mathf.Clamp((x-xMin)/cell,0,nx-1.0001f),fz=Mathf.Clamp((z-zMin)/cell,0,nz-1.0001f);int i=(int)fx,k=(int)fz;fx-=i;fz-=k;int a=k*nx+i;
                return Mathf.Lerp(Mathf.Lerp(g[a],g[a+1],fx),Mathf.Lerp(g[a+nx],g[a+nx+1],fx),fz);
            };
        }
        // The omentum pull drags the stomach and bowel vertices nearest its contact. Once the veil lies on the organs the view ray meets it
        // lower and, the ray being oblique, further across the wound, so the pull picked vertices against the liver that the organ contact
        // blocked (self-test: stomach and bowel did not deform). The organs are chosen where the same view ray crosses the veil's former
        // depth (layer.depth_step*4 under the skin), so draping the veil changes the look, not which organ region a pull moves.
        Vector3 OmentumSelectionPoint(Vector3 contact)
        {
            if(!existing.Available||cameraView==null)return contact;float level=existing.PatientHeight(contact.x,contact.z)-F("layer.depth_step","m")*4;
            var ray=contact-cameraView.transform.position;if(!float.IsFinite(level)||contact.y>=level||ray.y>=0)return contact;
            return contact+ray*((level-contact.y)/ray.y);
        }
        // Height the cavity backdrop may reach over (x, world z): cavity.floor_gap under the lowest bottom of the given meshes within
        // cavity.floor_reach, on a cavity.floor_cell grid eroded and then smoothed by cavity.floor_blur_passes passes each; +infinity where
        // no mesh is near. The smoothed field is never above the unsmoothed one, so the backdrop stays under every mesh it was lowered for.
        // Lowest height the backdrop may take over (x, world z): cavity.floor_gap over the highest top of the given meshes within
        // cavity.floor_reach; -infinity where none is near. The deep CT great vessels lie under the bowel loops; the lowered backdrop
        // must stay over them, or they show blue and red through the retracted wound (HILUM-CAPTURE-106). Its plateau over the vessels
        // is smoothed by cavity.ceiling_blur_passes: with the kidneys no longer drawn (H117) the plateau edge showed as a stair-stepped
        // salmon patch past the omentum end (HILUM-CAPTURE-155, 156 px).
        Func<float,float,float> CavityCeiling(float xMin,float xMax,float zMin,float zMax,params MeshFilter[] meshes)
        {
            var flipped=CavityField(xMin,xMax,zMin,zMax,true,meshes,(int)F("cavity.ceiling_blur_passes","count"));return (x,z)=>-flipped(x,z);
        }
        Func<float,float,float> CavityFloor(float xMin,float xMax,float zMin,float zMax,params MeshFilter[] meshes)=>CavityField(xMin,xMax,zMin,zMax,false,meshes,(int)F("cavity.floor_blur_passes","count"));
        // Display-only small bowel that fills the opening once the spleen lies outside (#225): after a live splenectomy the wound is full of
        // bowel and fat with no floor in view, while the CT loops leave the brown backdrop open. One folded tube lies just under the height
        // the omentum rests at, so the CT organs, wherever they reach higher, cover it. No collider, not part of any contact or judgement set.
        // It runs on under the body wall on both sides, over a bed of the same tissue: the cavity is wider than the opening, and the dish that
        // rose to the wall bottoms showed as an empty dark strip under the far wall. The dish is hidden while the filling is shown.
        GameObject cavityFill;Mesh cavityBed,cavityBedLevel; // the floor under the bowel as it is drawn, and as it holds blood
        void BuildCavityFill(float halfWidth,float zMin,float zMax,Func<float,float,float> floor,Func<float,float,float> ceiling)
        {
            float radius=F("cavity.fill_radius","m"),warp=F("cavity.fill_warp","m"),wave=F("cavity.fill_wavelength","m"),drop=F("cavity.fill_drop","m"),pitch=F("cavity.fill_pitch","ratio")*2*radius;const int sides=16;
            float Level(float x,float z){float y=existing.Available?existing.PatientHeight(x,z):float.NaN;return (float.IsFinite(y)?y-F("layer.depth_step","m")*4:F("pedicle.start_y","m"))-F("omentum.sink","m");}
            var cover=OmentumCover(Level,-halfWidth,halfWidth,zMin,zMax);
            // Past the opening the rest height keeps its depth under the skin.
            float Rest(float x,float z){float cx=Mathf.Clamp(x,-halfWidth,halfWidth),cz=Mathf.Clamp(z,zMin,zMax);return cover(cx,cz)+Mathf.Min(0,Level(x,z)-Level(cx,cz));}
            float Wave(float x,float z,float row){return 2*Mathf.PerlinNoise(x/wave+row,z/wave+row*.37f)-1;}
            // The bowel stops under the caudal liver edge: the liver lies in front of it, as in live surgery.
            float cranial=0;var liver=referenceOrgans["liver"].GetComponent<MeshFilter>();var inside=new List<float>();
            foreach(var p in liver.sharedMesh.vertices){var w=liver.transform.TransformPoint(p);if(Mathf.Abs(w.x)<=halfWidth){inside.Add(w.z);cranial+=w.z;}}
            float from=zMin,to=zMax;if(inside.Count>0){cranial/=inside.Count;if(cranial>(zMin+zMax)/2)to=Mathf.Min(to,Mathf.Min(inside.ToArray())+radius);else from=Mathf.Max(from,Mathf.Max(inside.ToArray())-radius);}
            // Hilbert curves of 8x8 cells chained along the wound: neighbouring loops turn every way and never cross.
            const int order=8;int patches=Mathf.CeilToInt((to-from)/(order*pitch));var path=new List<Vector2>();
            for(int k=0;k<patches;k++)for(int d=0;d<order*order;d++)
            {
                int hx=0,hy=0,rest=d;for(int size=1;size<order;size*=2){int rx=1&(rest/2),ry=1&(rest^rx);if(ry==0){if(rx==1){hx=size-1-hx;hy=size-1-hy;}(hx,hy)=(hy,hx);}hx+=size*rx;hy+=size*ry;rest/=4;}
                float x=(hy-(order-1)/2f)*pitch,z=(cranial>(zMin+zMax)/2?to-(k*order+hx)*pitch:from+(k*order+hx)*pitch);
                path.Add(new Vector2(x+warp*Wave(x,z,11.3f),z+warp*Wave(x,z,47.9f)));
            }
            for(int pass=0;pass<3;pass++){var next=new List<Vector2>{path[0]};for(int i=0;i+1<path.Count;i++){next.Add(Vector2.Lerp(path[i],path[i+1],.25f));next.Add(Vector2.Lerp(path[i],path[i+1],.75f));}next.Add(path[path.Count-1]);path=next;}
            // Rounds the turns, so the inner side of a tight bend does not fold through itself.
            for(int pass=0;pass<12;pass++){var next=new List<Vector2>(path);for(int i=1;i+1<path.Count;i++)next[i]=path[i]/2+(path[i-1]+path[i+1])/4;path=next;}
            // The CT stomach stays in view (user decision): the bowel passes under it.
            var stomach=new HashSet<(int,int)>();var stomachMesh=referenceOrgans["stomach"].GetComponent<MeshFilter>();int near=Mathf.CeilToInt(2*radius/drop);
            foreach(var p in stomachMesh.sharedMesh.vertices){var w=stomachMesh.transform.TransformPoint(p);stomach.Add((Mathf.RoundToInt(w.x/drop),Mathf.RoundToInt(w.z/drop)));}
            float Under(float x,float z){int cx=Mathf.RoundToInt(x/drop),cz=Mathf.RoundToInt(z/drop);float gap=near;for(int dz=-near;dz<=near;dz++)for(int dx=-near;dx<=near;dx++)if(stomach.Contains((cx+dx,cz+dz)))gap=Mathf.Min(gap,Mathf.Sqrt(dx*dx+dz*dz));return 4*radius*Mathf.SmoothStep(1,0,gap/near);}
            // Outside the opening the folded loops ran straight at the viewer and read as pillars under the far wall (#225), so there they sink
            // under the bed and two loops run along each wall instead.
            float Beside(float x)=>Mathf.SmoothStep(0,1,(Mathf.Abs(x)-halfWidth+1.5f*pitch)/pitch);
            var v=new List<Vector3>();var t=new List<int>();
            void Tube(List<Vector2> course,float sunk,float lower=0)
            {
                var line=new List<Vector3>();int first=v.Count;
                foreach(var p in course)line.Add(new Vector3(p.x,Rest(p.x,p.y)-drop-radius-Under(p.x,p.y)-sunk*Beside(p.x)-lower+radius*.6f*Wave(p.x,p.y,83.1f),p.y));
                // The same rounding for the steps in height.
                for(int pass=0;pass<24;pass++){var next=new List<Vector3>(line);for(int i=1;i+1<line.Count;i++)next[i]=line[i]/2+(line[i-1]+line[i+1])/4;line=next;}
                var up=Vector3.up;float arc=0;
                for(int i=0;i<line.Count;i++)
                {
                    var along=(line[Mathf.Min(i+1,line.Count-1)]-line[Mathf.Max(i-1,0)]).normalized;up=Vector3.ProjectOnPlane(up,along).normalized;var side=Vector3.Cross(along,up);if(i>0)arc+=Vector3.Distance(line[i],line[i-1]);
                    float wide=radius*(1+.18f*(2*Mathf.PerlinNoise(arc/(radius*2.2f),3.7f+first)-1));
                    for(int j=0;j<sides;j++){float w=2*Mathf.PI*j/sides;v.Add(organs.transform.InverseTransformPoint(line[i]+(up*Mathf.Cos(w)+side*Mathf.Sin(w))*wide));if(i>0){int k=(j+1)%sides,b=first+(i-1)*sides;t.AddRange(new[]{b+j,b+sides+j,b+k,b+k,b+sides+j,b+sides+k});}}
                }
            }
            Tube(path,3*radius);
            // The warp opens gaps between the loops. Under the thinner wall the lining below showed through one at the caudal tip, beside a
            // straight loop edge, so the same loops lie once more half a step over and one radius lower.
            Tube(path.ConvertAll(p=>p+Vector2.one*pitch/2),3*radius,radius);
            for(int side=-1;side<=1;side+=2)for(int row=0;row<2;row++)
            {
                var course=new List<Vector2>();int steps=Mathf.CeilToInt((to-from)/(radius/4));
                for(int i=0;i<=steps;i++){float z=Mathf.Lerp(from,to,(float)i/steps);course.Add(new Vector2(side*(halfWidth+(row-.5f)*pitch)+warp*Wave(side*halfWidth,z,29.3f)+radius*.4f*Wave(side*halfWidth,z,61.7f+row),z));}
                Tube(course,0);
            }
            cavityFill=new GameObject("Display bowel filling the opened cavity");cavityFill.transform.SetParent(organs.transform,false);
            var mesh=new Mesh{name="Cavity fill bowel",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(v);mesh.SetUVs(0,v);/* its place, for the fine surface (CloseDetail.hlsl) */mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
            if(Vector3.Dot(mesh.normals[0],organs.transform.InverseTransformVector(Vector3.up))<0){t.Reverse();mesh.SetTriangles(t,0);mesh.RecalculateNormals();}
            cavityFill.AddComponent<MeshFilter>().sharedMesh=mesh;var tissue=new Material(referenceOrgans["bowel"].GetComponent<MeshRenderer>().sharedMaterial){name="Cavity fill bowel"};tissue.SetFloat("_Unclipped",1);windowMaterials.Add(tissue);
            cavityFill.AddComponent<MeshRenderer>().sharedMaterial=tissue;cavityFill.SetActive(false);
            // The bed: at the middle of the loops, under every CT organ (floor) and over the deep CT vessels (ceiling), as the dish was.
            const int across=48,lengthwise=96;var bedVertices=new List<Vector3>();var levelVertices=new List<Vector3>();var bedTriangles=new List<int>();float reachX=order*pitch/2,reachZ=4*radius;
            for(int k=0;k<=lengthwise;k++)for(int i=0;i<=across;i++)
            {
                float x=Mathf.Lerp(-reachX,reachX,(float)i/across),z=Mathf.Lerp(zMin-reachZ,zMax+reachZ,(float)k/lengthwise),y=Rest(x,z)-drop-1.5f*radius;
                y=Mathf.Max(Mathf.Min(y,floor(x,z)),ceiling(x,z));
                // The outer quarter turns up to the inside of the body wall, so no view under the wall leaves the cavity (it met the inside of the golden's coat). Only the outermost twentieth and only part of the way: a full rise stood in front of the wall as a wavy ledge (N408).
                float outer=Mathf.Max(Mathf.Abs(x)/reachX,Mathf.Abs(z-(zMin+zMax)/2)/((zMax-zMin)/2+reachZ)),wall=existing.Available?existing.PatientHeight(x,z)-F("layer.depth_step","m")*2:float.NaN;
                if(float.IsFinite(wall))y=Mathf.Lerp(y,wall,Mathf.SmoothStep(0,1,(outer-.95f)*4));
                levelVertices.Add(organs.transform.InverseTransformPoint(new Vector3(x,y,z)));
                // Past the middle of the liver it sinks away: level to its end it stood in front of the body wall beside the golden's liver, a light slab with ruled edges (N880). Only to the eye: as a hollow it took in so much blood that the pool stood 36 mm lower.
                if(inside.Count>0)y-=0.06f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(cranial,cranial>(zMin+zMax)/2?zMax+reachZ:zMin-reachZ,z));
                bedVertices.Add(organs.transform.InverseTransformPoint(new Vector3(x,y,z)));
                if(k>0&&i>0){int a=(k-1)*(across+1)+i-1,c=a+across+1;bedTriangles.AddRange(new[]{a,c,a+1,a+1,c,c+1});}
            }
            var bed=new GameObject("Display tissue bed under the bowel");bed.transform.SetParent(cavityFill.transform,false);var bedMesh=new Mesh{name="Cavity fill bed"};
            bedMesh.SetVertices(bedVertices);bedMesh.SetTriangles(bedTriangles,0);bedMesh.RecalculateNormals();bedMesh.RecalculateBounds();
            cavityBed=bedMesh;cavityBedLevel=new Mesh{name="Cavity fill bed, level"};cavityBedLevel.SetVertices(levelVertices);cavityBedLevel.SetTriangles(bedTriangles,0);
            bed.AddComponent<MeshFilter>().sharedMesh=bedMesh;// Bowel vessel lines on this smooth sheet read as a printed pattern, so it stays plain.
            var plain=new Material(tissue){name="Cavity fill bed"};plain.SetFloat("_VesselStrength",0);plain.SetVector("_SerosaSize",Vector4.zero);float shade=F("organ.cavity_shade","ratio");
            // It stands for the body wall lining past the organs: the peritoneum of the cut wall, with little gloss. In the bowel's colour,
            // darkened with depth like the organs, it read as a brown or black hole between the far wound wall and the bowel (#225 T4).
            // Muscle shows through the thin lining: in the peritoneum's colour alone its shaded part above the liver was a flat grey-brown.
            plain.color=Color.Lerp(C("layer.peritoneum_color"),C("layer.muscle_color"),0.6f);plain.SetFloat("_CavityBackdrop",1);plain.SetFloat("_CavityShade",1);plain.SetFloat("_Glossiness",plain.GetFloat("_Glossiness")*shade);plain.SetFloat("_Sheen",0);windowMaterials.Add(plain);bed.AddComponent<MeshRenderer>().sharedMaterial=plain;
            Debug.Log("DCL_CAVITY_FILL vertices="+v.Count+" from="+from.ToString("F3")+" to="+to.ToString("F3"));
        }
        // Lowest mesh bottom minus the gap (top=false), or the negated highest top plus the gap (top=true), so both are a "min" field.
        Func<float,float,float> CavityField(float xMin,float xMax,float zMin,float zMax,bool top,MeshFilter[] meshes,int passes)
        {
            float cell=F("cavity.floor_cell","m"),reach=F("cavity.floor_reach","m"),gap=F("cavity.floor_gap","m"),release=F("cavity.floor_release","m");
            if(!(release>0)||!(cell>0)||!(reach>=0)||!(gap>=0)||passes<0||!(xMax>xMin)||!(zMax>zMin))throw new ArgumentException("Invalid cavity floor");
            var bottom=new Dictionary<(int,int),float>();
            foreach(var f in meshes)
            {
                if(f==null||f.sharedMesh==null)continue;
                foreach(var p in f.sharedMesh.vertices){var w=f.transform.TransformPoint(p);float h=top?-w.y:w.y;var key=(Mathf.RoundToInt(w.x/cell),Mathf.RoundToInt(w.z/cell));bottom[key]=bottom.TryGetValue(key,out float y)?Mathf.Min(y,h):h;}
            }
            int r=Mathf.CeilToInt(reach/cell),nx=Mathf.CeilToInt((xMax-xMin)/cell)+1,nz=Mathf.CeilToInt((zMax-zMin)/cell)+1;var raw=new float[nx*nz];
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
            {
                int cx=Mathf.RoundToInt((xMin+i*cell)/cell),cz=Mathf.RoundToInt((zMin+k*cell)/cell);float b=float.PositiveInfinity;
                for(int dz=-r;dz<=r;dz++)for(int dx=-r;dx<=r;dx++)if(dx*dx+dz*dz<=r*r&&bottom.TryGetValue((cx+dx,cz+dz),out float h))b=Mathf.Min(b,h);
                raw[k*nx+i]=b-gap;
            }
            // Erode (3x3 minimum) then blur (3x3 mean over finite cells) the same number of passes: every blurred cell averages values
            // that already include it, so the result never rises above the raw field and needs no per-cell clamp. Clamping the blurred
            // field to the raw one per cell left floor_cell-spaced steps under the walls (HILUM-CAPTURE-116).
            var g=(float[])raw.Clone();var next=new float[g.Length];
            for(int pass=0;pass<passes;pass++)
            {
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float m=float.PositiveInfinity;for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int a=i+dx,b=k+dz;if(a<0||a>=nx||b<0||b>=nz)continue;m=Mathf.Min(m,g[b*nx+a]);}next[k*nx+i]=m;}
                var swap=g;g=next;next=swap;
            }
            for(int pass=0;pass<passes;pass++)
            {
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float sum=0;int c=0;for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++){int a=i+dx,b=k+dz;if(a<0||a>=nx||b<0||b>=nz||!float.IsFinite(g[b*nx+a]))continue;sum+=g[b*nx+a];c++;}next[k*nx+i]=float.IsFinite(g[k*nx+i])&&c>0?sum/c:g[k*nx+i];}
                var swap=g;g=next;next=swap;
            }
            return (x,z)=>
            {
                // Bilinear where all four cells are constrained (nearest-cell lookup terraced the backdrop); nearest otherwise.
                float fx=Mathf.Clamp((x-xMin)/cell,0,nx-1.0001f),fz=Mathf.Clamp((z-zMin)/cell,0,nz-1.0001f);int i=(int)fx,k=(int)fz;fx-=i;fz-=k;int a=k*nx+i;
                float c00=g[a],c10=g[a+1],c01=g[a+nx],c11=g[a+nx+1];
                if(float.IsFinite(c00)&&float.IsFinite(c10)&&float.IsFinite(c01)&&float.IsFinite(c11))return Mathf.Lerp(Mathf.Lerp(c00,c10,fx),Mathf.Lerp(c01,c11,fx),fz);
                // At the edge of the constrained area an unconstrained corner stands cavity.floor_release above the highest constrained one,
                // so the field rises smoothly out of reach instead of switching cell by cell: the nearest-cell lookup here stair-stepped the
                // backdrop along that edge, a dark comb at the far wound wall once the CT fit enlarged the scene (fitted close-c 204/205).
                float top=float.NegativeInfinity;foreach(var c in new[]{c00,c10,c01,c11})if(float.IsFinite(c))top=Mathf.Max(top,c);if(!float.IsFinite(top))return float.PositiveInfinity;
                float cap=top+release;float F0(float c)=>float.IsFinite(c)?c:cap;
                return Mathf.Lerp(Mathf.Lerp(F0(c00),F0(c10),fx),Mathf.Lerp(F0(c01),F0(c11),fx),fz);
            };
        }
        // Retracted wound (user 2026-11-19 "B 진행", cavity depth review B): during stages 6-10 the laparotomy is held open wider than the
        // cut (cut.retraction times cut.half_width), so the walls, organ window, cavity backdrop and sponges widen with it
        // (the stage-6 peritoneal veil keeps the cut width; the omentum veil runs omentum.veil_width_scale wide, #274 A2); closure starts from the
        // un-retracted cut at stage 11, as the retractor comes out before the body wall is closed.
        readonly List<Material> windowMaterials=new List<Material>();
        float StageRetraction=>!home&&!complete&&stage>=6&&stage<=10?F("cut.retraction","ratio"):1;
        // Organ window ceiling (#225 far wall, 2026-12-15): organs darken with depth below (and, since #274 A3, are no longer clipped above) a ceiling one layer.depth_step
        // under the skin. It was the level drape.top_y - depth_step, which matched a level belly; the patients' ventral skin rises about
        // 15 cm toward the xiphoid over the cut, so once the CT block was pitched to follow it (ct.fit.<patient>_pitch) the cranial organs
        // were cut off by the level ceiling, and before that every organ read 4+ cm deep (the F3 dark cavity). The ceiling is now a line
        // along the cut under the lowest skin across the retracted window (33 x 9 samples): the least-squares slope, lowered until no
        // sample is above it, minus depth_step (_Window.z at the field centre plus _WindowSlope per metre of z); a midline line rode above
        // the flank skin and let the stage-7 spleen show through it. Without the patient exterior it stays level at drape.top_y - depth_step.
        Vector2 organCeiling;float organCeilingFieldZ;
        float OrganCeiling(float z)=>organCeiling.x+organCeiling.y*(z-organCeilingFieldZ);
        void FitOrganCeiling(float fieldZ,float halfLength)
        {
            float step=F("layer.depth_step","m");organCeilingFieldZ=fieldZ;organCeiling=new Vector2(F("drape.top_y","m")-step,0);
            if(existing.Available)
            {
                const int samples=33,across=9;float halfWidth=F("cut.half_width","m")*F("cut.retraction","ratio");var zs=new float[samples];var ys=new float[samples];double sz=0,sy=0,szz=0,szy=0;
                for(int i=0;i<samples;i++)
                {
                    float z=Mathf.Lerp(-halfLength,halfLength,i/(samples-1f)),y=float.PositiveInfinity;
                    for(int j=0;j<across;j++)y=Mathf.Min(y,existing.PatientHeight(Mathf.Lerp(-halfWidth,halfWidth,j/(across-1f)),fieldZ+z));
                    if(!float.IsFinite(y))throw new InvalidOperationException("Organ ceiling: the patient skin does not cover the retracted window");
                    zs[i]=z;ys[i]=y;sz+=z;sy+=y;szz+=z*z;szy+=z*y;
                }
                double slope=(samples*szy-sz*sy)/(samples*szz-sz*sz),centre=(sy-slope*sz)/samples;
                for(int i=0;i<samples;i++)centre=Math.Min(centre,ys[i]-slope*zs[i]);
                organCeiling=new Vector2((float)centre-step,(float)slope);
            }
            // The cavity backdrop takes the same depth shade (it lay in the shadow of the far wall before; between the raised loops it
            // faced the lamp and read white).
            var dish=procedureVisuals.CavityMaterial;dish.SetFloat("_CavityBackdrop",1);dish.SetFloat("_CavityShade",F("organ.cavity_shade","ratio"));dish.SetFloat("_CavityDepth",F("organ.cavity_depth","m"));
            foreach(var m in new List<Material>(windowMaterials){dish})if(m.HasProperty("_WindowSlope")){var w=m.GetVector("_Window");w.z=organCeiling.x;m.SetVector("_Window",w);m.SetFloat("_WindowSlope",organCeiling.y);}
            Debug.Log("DCL_ORGAN_CEILING centre="+organCeiling.x.ToString("F4")+" slope="+organCeiling.y.ToString("F4")+" level="+(F("drape.top_y","m")-step).ToString("F4"));
        }
        // The part of the net that lies in the shadow of the wound edge takes the same reddening as its deep part (omentum.shade_redden, N166).
        Material NetMaterial(Texture2D lace,Texture2D gloss,float smoothness,float metallic,float xMin,float xMax,float zMin,float zMax)
        {var m=SpleenCapsule.OmentumMaterial(lace,gloss,smoothness,metallic,xMin,xMax,zMin,zMax);m.SetFloat("_ShadeRedden",F("omentum.shade_redden","ratio"));
            CloseDetail(m,"_Detail","SerosaDetail","bowel.detail_",.05f);m.SetVector("_DetailForm",new Vector4(F("bowel.detail_relief","ratio"),0,0,0));return m;} // breaks up the lamp's glint, which ran along the rows of the coarse sheet as thin white lines (N672)
        // C: multiplies the lace albedo, laid over [xMin,xMax] x [zMin,zMax], by the organ cavity shade at the sheet height there.
        // #225 A-fat (2026-12-15): the laces are sRGB textures, so the shade multiplied their stored (gamma) values and darkened them by
        // shade^2.2 in linear light, where OperativeSurface darkens the organs under them by shade (0.35 -> 0.10 instead of 0.35):
        // the cream fat bands came out dim khaki-olive over the bowel, live omentum is bright cream (VetDojo V1 03:20, 04:10).
        // The stored value now takes shade^(1/2.2) (sRGB as a 2.2 power), so the lace darkens in linear light like the organs.
        void ShadeOmentumByDepth(Texture2D lace,float xMin,float xMax,float zMin,float zMax,Func<float,float,float> height)
        {
            // Green and blue fall by a further power of the shade (omentum.shade_redden): cream fat darkened evenly turns olive, tissue in shade turns brown-red.
            float shade=F("organ.cavity_shade","ratio"),depth=F("organ.cavity_depth","m"),redden=F("omentum.shade_redden","ratio");const float encode=1/2.2f;
            var px=lace.GetPixels();int w=lace.width,h=lace.height;
            // Startup (2026-12-12): height is a read-only lookup, so rows run in parallel with unchanged pixels.
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0,h),rows=>{for(int y=rows.Item1;y<rows.Item2;y++)for(int x=0;x<w;x++)
            {
                float wx=Mathf.Lerp(xMin,xMax,(x+.5f)/w),wz=Mathf.Lerp(zMin,zMax,(y+.5f)/h),s=Mathf.Pow(Mathf.Lerp(1,shade,Mathf.Clamp01((OrganCeiling(wz)-height(wx,wz))/Mathf.Max(depth,1e-4f))),encode);
                var c=px[y*w+x];float cool=s*Mathf.Pow(s,redden);px[y*w+x]=new Color(c.r*s,c.g*cool,c.b*cool,c.a);
            }});
            lace.SetPixels(px);lace.Apply();
        }
    }
}
