"""Non-destructive low-poly survival kit for the connected Blender scene."""
import bpy, math, json
from pathlib import Path
ROOT=Path(r'C:/Users/leeda/Documents/UnityProjects/project-planet')
OUT=ROOT/'Assets/MassiveArmy/Resources/MassiveArmy/SurvivalNature'
SOURCE=ROOT/'ArtSource/SurvivalNature.blend'
NAME='SurvivalNature_20261120'
if bpy.data.collections.get(NAME) or SOURCE.exists(): raise RuntimeError('Survival nature kit already exists; preserve artist edits')
OUT.mkdir(parents=True,exist_ok=True);SOURCE.parent.mkdir(parents=True,exist_ok=True)
collection=bpy.data.collections.new(NAME);bpy.context.scene.collection.children.link(collection)
colors={'bark':(.25,.12,.055),'wood':(.57,.34,.14),'leaf':(.19,.42,.12),'pine':(.08,.27,.16),'dry':(.58,.46,.19),'stone':(.39,.43,.46),'iron':(.53,.26,.16),'copper':(.64,.39,.17),'sulfur':(.72,.69,.18),'berry':(.38,.07,.19),'fruit':(.78,.12,.055),'carrot':(.95,.37,.06),'vegetable':(.38,.6,.16),'steel':(.34,.39,.43),'fur':(.48,.29,.15),'white':(.8,.76,.64),'wolf':(.31,.34,.36),'dark':(.07,.06,.045)}
materials={}
for key,c in colors.items():
 m=bpy.data.materials.new(NAME+'_'+key);m.diffuse_color=(*c,1);materials[key]=m
assets={};current=None;offset=(0,0,0)
def part(label,verts,faces,mat):
 mesh=bpy.data.meshes.new(current+'_'+label);mesh.from_pydata(verts,[],faces);mesh.update();obj=bpy.data.objects.new(current+'_'+label,mesh);collection.objects.link(obj);obj.location=offset;obj.data.materials.append(materials[mat]);assets[current].append((obj,mat));return obj
def box(label,p,s,mat):
 v=[(p[0]+x*s[0]/2,p[1]+y*s[1]/2,p[2]+z*s[2]/2) for z in [-1,1] for y in [-1,1] for x in [-1,1]]
 return part(label,v,[(0,2,3,1),(4,5,7,6),(0,1,5,4),(2,6,7,3),(0,4,6,2),(1,3,7,5)],mat)
def cone(label,p,r,h,mat,top=0,n=7):
 v=[(p[0]+rr*math.cos(i*2*math.pi/n),p[1]+rr*math.sin(i*2*math.pi/n),p[2]+z) for rr,z in [(r,0),(top,h)] for i in range(n)]
 f=[tuple(reversed(range(n))),tuple(range(n,2*n))]+[(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)];return part(label,v,f,mat)
def ball(label,p,s,mat):
 n=8;rings=5;v=[(p[0],p[1],p[2]+s[2])]
 for j in range(1,rings):
  a=math.pi*j/rings
  for i in range(n):
   b=2*math.pi*i/n;v.append((p[0]+s[0]*math.sin(a)*math.cos(b),p[1]+s[1]*math.sin(a)*math.sin(b),p[2]+s[2]*math.cos(a)))
 v.append((p[0],p[1],p[2]-s[2]));f=[(0,1+i,1+(i+1)%n) for i in range(n)]
 for j in range(rings-2):
  for i in range(n):
   a=1+j*n+i;b=1+j*n+(i+1)%n;f.append((a,a+n,b+n,b))
 last=1+(rings-2)*n;bottom=len(v)-1;f += [(bottom,last+(i+1)%n,last+i) for i in range(n)];return part(label,v,f,mat)
def start(name):
 global current,offset
 current=name;offset=((len(assets)%7)*11,(len(assets)//7)*11,0);assets[name]=[]
for kind in ['stone','iron','copper','sulfur']:
 start(kind+'-node');ball('rock',(0,0,.65),(1.0,.8,.85),'stone')
 if kind!='stone':
  for i in range(5):
   a=i*2.4;ball('vein'+str(i),(.65*math.cos(a),.5*math.sin(a),.8+.15*(i%2)),(.26,.23,.22),kind)
for kind in ['oak','pine','palm']:
 start(kind+'-tree');cone('trunk',(0,0,0),.32,5,'bark',.18)
 if kind=='pine':
  for i in range(4):cone('crown'+str(i),(0,0,1.5+i*1.1),2.0-i*.35,2.4,'pine')
 elif kind=='oak':
  for i,p in enumerate([(0,0,5),(-1,0,4.2),(1,.4,4.6),(0,-1,4.4)]):ball('crown'+str(i),p,(1.9,1.6,1.7),'leaf')
 else:
  for i in range(7):
   a=i*2*math.pi/7;part('frond'+str(i),[(0,0,5.2),(2.8*math.cos(a),2.8*math.sin(a),4.7),(1.5*math.cos(a+.3),1.5*math.sin(a+.3),5.25)],[(0,1,2)],'leaf')
start('stump');cone('bark',(0,0,0),.55,.65,'bark',.45);cone('cut',(0,0,.651),.43,.025,'wood',.43)
for kind in ['bush','kindling-bush','berry-bush','fruit-bush','vegetable-plant']:
 start(kind);cone('stem',(0,0,0),.1,.75,'bark',.04)
 for i in range(3):ball('leaf'+str(i),((i-1)*.35,0,.55+i*.15),(.55,.45,.5),'dry' if kind=='kindling-bush' else 'leaf')
 if kind in ['berry-bush','fruit-bush','vegetable-plant']:
  for i in range(5):
   a=i*2.4;ball('crop'+str(i),(.48*math.cos(a),.4*math.sin(a),.65+(i%2)*.22),(.11,.11,.12),'berry' if kind=='berry-bush' else 'fruit' if kind=='fruit-bush' else 'vegetable')
for name,color in [('apple','fruit'),('berries','berry'),('potato','wood'),('cabbage','vegetable')]:
 start(name);ball('food',(0,0,.1),(.12,.11,.12),color)
start('carrot');cone('root',(0,0,0),.055,.25,'carrot',.015);cone('leaves',(0,0,.25),.09,.12,'leaf')
for name in ['axe','pickaxe','hunting-knife','hunting-rifle']:
 start(name)
 if name=='hunting-rifle':
  box('stock',(0,.1,.03),(.08,.48,.12),'wood');box('action',(0,-.16,.08),(.09,.25,.1),'steel');box('barrel',(0,-.49,.1),(.035,.48,.035),'steel');box('grip',(0,.12,-.08),(.06,.13,.16),'wood')
 elif name=='hunting-knife':
  box('grip',(0,0,.09),(.04,.05,.18),'wood');part('blade',[(-.035,-.008,.18),(.035,-.008,.18),(0,-.008,.4),(-.035,.008,.18),(.035,.008,.18),(0,.008,.4)],[(0,1,2),(3,5,4),(0,3,4,1),(0,2,5,3),(1,4,5,2)],'steel')
 else:
  cone('handle',(0,0,0),.035,.85,'wood',.025)
  if name=='axe':box('head',(.09,0,.75),(.32,.07,.2),'steel')
  else:part('head',[(-.4,0,.67),(0,-.055,.82),(.4,0,.67),(0,.055,.82),(0,0,.9)],[(0,1,4),(1,2,4),(2,3,4),(3,0,4),(0,3,2,1)],'steel')
for name in ['deer','rabbit','wolf','bear']:
 start(name);small=name=='rabbit';height=.28 if small else 1.0 if name!='bear' else .85;body=.28 if small else .8;fur='white' if small else 'wolf' if name=='wolf' else 'dark' if name=='bear' else 'fur'
 ball('body',(0,0,height),(.18 if small else .35,body,.22 if small else .5),fur);ball('head',(0,-body*.9,height+.15),(.13 if small else .24,.18 if small else .3,.17 if small else .3),fur)
 for i,(x,y) in enumerate([(-1,-1),(1,-1),(-1,1),(1,1)]):box('leg'+str(i),(x*(.12 if small else .23),y*body*.6,height*.5),(.07 if small else .12,.1 if small else .15,height),fur)
 for i in [-1,1]:cone('ear'+str(i),(i*(.08 if small else .15),-body*.9,height+.3),.055 if small else .09,.35 if small else .2,fur)
 if name=='deer':
  for i in [-1,1]:cone('antler'+str(i),(i*.18,-.65,1.4),.035,.5,'wood',.012)
 for i in [-1,1]:ball('eye'+str(i),(i*(.11 if small else .19),-body*.9-.12,height+.18),(.025,.025,.025),'dark')
mtl=''.join('newmtl '+NAME+'_'+k+'\nKd '+' '.join(map(str,c))+'\nKa 0 0 0\nKs 0 0 0\n\n' for k,c in colors.items());(OUT/'survival_nature.mtl').write_text(mtl)
summary=[]
for name,parts in assets.items():
 lines=['mtllib survival_nature.mtl','s off'];base=1;tris=0
 for obj,mat in parts:
  lines+=[('g ' if name in ['deer','rabbit','wolf','bear'] else 'o ')+obj.name,'usemtl '+materials[mat].name]
  for v in obj.data.vertices:lines.append('v %.6f %.6f %.6f'%(v.co.x,v.co.z,-v.co.y))
  for face in obj.data.polygons:lines.append('f '+' '.join(str(base+i) for i in face.vertices));tris+=len(face.vertices)-2
  base+=len(obj.data.vertices)
 (OUT/(name+'.obj')).write_text('\n'.join(lines)+'\n');summary.append({'id':name,'triangles':tris,'parts':len(parts)})
(OUT/'asset-manifest.json').write_text(json.dumps({'style':'flat shaded low poly','assets':summary},indent=2))
bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE),copy=True)
result={'collection':NAME,'assets':len(summary),'source':str(SOURCE),'export':str(OUT),'triangles':sum(a['triangles'] for a in summary)}
