"""Validate versioned surgery display inputs; shared hook calls this additively."""
import math,re
PROFILE='Applications/CTSplenectomy/Assets/Resources/SurgeryProfile.json'
CONSUMER_PATHS=['Applications/CTSplenectomy/Assets/Surgery/Runtime/'+name+'.cs' for name in ('SurgeryWorld','SutureClosure','SutureSkinBridge')]
UNITS={'m','s','deg','deg_per_px','linear_rgb','ratio','relative_intensity','cycles_per_m','pi_ratio','per_s','px','count','kg','ml_per_kg','ml_per_kg_min','mmHg','per_min'}
def validate_profile(document):
    if document.get('schemaVersion')!=1 or not document.get('profileVersion'):raise ValueError('Surgery profile schema/version')
    sources={s['id'] for s in document['sources']}
    human={s['id'] for s in document['sources'] if s.get('sourceSpecies')=='human'}
    dog={s['id'] for s in document['sources'] if s.get('sourceSpecies')=='dog'}
    if len(sources)!=len(document['sources']):raise ValueError('Duplicate surgery source')
    result={}
    for p in document['parameters']:
        for key in ('id','unit','classification','sourceId','rationale','uncertainty','consumer','version'):
            if not p.get(key):raise ValueError('Missing surgery provenance '+key)
        if 'surgery.'+p['id'] in result or p['unit'] not in UNITS or (p['classification'] not in {'engineering','legacy_contract'} and not (p['classification']=='human_proxy' and p['sourceId'] in human and p.get('isProxy') is True and p.get('targetSpecies')=='dog') and not (p['classification']=='measured' and p['sourceId'] in dog)) or p['sourceId'] not in sources or not p.get('version'):raise ValueError('Invalid surgery input '+p['id'])
        values=[p.get(k) for k in ('value','minimum','maximum')]
        if any(isinstance(v,bool) or not isinstance(v,(int,float)) or not math.isfinite(v) for v in values) or not values[1]<=values[0]<=values[2]:raise ValueError('Non-finite/out-of-range surgery input '+p['id'])
        if p['unit']=='linear_rgb' and not 0<=p['value']<=1:raise ValueError('Surgery color range')
        if p['unit'] in {'px','count'} and (p['value']<=0 or p['value']!=int(p['value'])):raise ValueError('Surgery integer input')
        result['surgery.'+p['id']]=p
    if not result:raise ValueError('Empty surgery profile')
    return result

def validate_consumers(document, raw):
    parameters={p['id']:p for p in document['parameters']}
    text=raw.decode('utf-8-sig')
    required={}
    for key,unit in re.findall(r'(?:F|profile\.Get)\("([^"\n]+)","([^"\n]+)"\)',text):required[key]=unit
    for left,right,unit in re.findall(r'F\(\s*\w+\s*\?\s*"([^"\n]+)"\s*:\s*"([^"\n]+)"\s*,\s*"([^"\n]+)"\s*\)',text):
        required[left]=unit;required[right]=unit
    for key,unit in re.findall(r'V\("([^"\n]+)","([^"\n]+)"\)',text):
        for axis in 'xyz':required[key+'.'+axis]=unit
    for key in re.findall(r'C\("([^"\n]+)"\)',text):
        for axis in 'rgb':required[key+'.'+axis]='linear_rgb'
    for key,unit in required.items():
        if key not in parameters or parameters[key]['unit']!=unit:raise ValueError('Missing/wrong-unit surgery consumer input '+key)
    return required

def unused_inputs(document, text):
    # Registry ids no source string reaches (repo audit D-4). An id counts as read when a string literal equals it or its .x/.y/.z/.r/.g/.b base,
    # an interpolated literal such as $"pose.{name}.joint" matches it, or it splits into two literals such as "liver" + ".mottle".
    # ponytail: the split rule is loose ("spleen" + ".mottle" counted as read before 2026-11-23); declare dynamic prefixes if that hides dead keys.
    lits=set(re.findall(r'"([^"\n]*)"',text))
    plain={l for l in lits if '{' not in l}
    heads=tuple({p['id'].split('.')[0]+'.' for p in document['parameters']})
    dynamic=[re.compile(re.sub(r'\\\{[^}]*\\\}','[^.]+',re.escape(l))) for l in lits if '{' in l and l.startswith(heads)]
    def read(i):
        for k in {i,re.sub(r'\.[xyzrgb]$','',i)}:
            if k in plain or any(d.fullmatch(k) for d in dynamic) or any(k[:j] in plain and k[j:] in plain for j in range(1,len(k)) if k[j]=='.'):return True
        return False
    return {p['id'] for p in document['parameters'] if not read(p['id'])}
