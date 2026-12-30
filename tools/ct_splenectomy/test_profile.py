"""Regression gates for malformed inputs and exact snapshot selection."""
import copy
import json
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
from validate_profile import PROFILE, validate_profile, validate_consumers, unused_inputs, CONSUMER_PATHS
ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/'tools/validation'))
import validate_numeric_provenance as shared

class ProfileTests(unittest.TestCase):
    def setUp(self):
        self.doc=json.loads((ROOT/PROFILE).read_text(encoding='utf-8'))
        self.world=b'\n'.join((ROOT/path).read_bytes() for path in CONSUMER_PATHS if (ROOT/path).exists())
    def test_every_input_is_read_by_some_source(self):
        text='\n'.join(p.read_text(encoding='utf-8-sig',errors='replace') for p in (ROOT/'Applications/CTSplenectomy/Assets').rglob('*.cs'))
        self.assertEqual(unused_inputs(self.doc,text),set())
    def test_unused_input_scanner_forms(self):
        doc={'parameters':[{'id':i} for i in ('a.b','a.c.x','pose.k.j','liver.m','dead.key')]}
        self.assertEqual(unused_inputs(doc,'F("a.b") V("a.c") $"pose.{n}.j" id+".m" "liver"'),{'dead.key'})
    def test_conditional_consumer_checks_both_branches(self):
        raw=b'F(tying?"camera.closure_fov":"camera.fov","deg")'
        used=validate_consumers(self.doc,raw)
        self.assertEqual(used,{'camera.closure_fov':'deg','camera.fov':'deg'})
        with self.assertRaises(ValueError):
            validate_consumers(self.doc,raw.replace(b'"deg"',b'"m"'))
    def test_duplicate_nonfinite_units_sources_and_ranges(self):
        for field,value in [('value',float('nan')),('value',True),('unit','unknown'),('sourceId','missing'),('minimum',float('inf')),('version','')]:
            with self.subTest(field=field):
                doc=copy.deepcopy(self.doc);doc['parameters'][0][field]=value
                with self.assertRaises(ValueError):validate_profile(doc)
        self.doc['parameters'].append(copy.deepcopy(self.doc['parameters'][0]))
        with self.assertRaises(ValueError):validate_profile(self.doc)
    def test_missing_or_wrong_unit_consumer_rejected(self):
        for parameters in (self.doc['parameters'][1:],copy.deepcopy(self.doc['parameters'])):
            doc=copy.deepcopy(self.doc);doc['parameters']=parameters
            if len(parameters)==len(self.doc['parameters']):doc['parameters'][0]['unit']='m'
            # Explicit fixture references the changed/missing parameter, independent of source call ordering.
            raw=('F("'+self.doc['parameters'][0]['id']+'","'+self.doc['parameters'][0]['unit']+'")').encode()
            with self.assertRaises(ValueError):validate_consumers(doc,raw)
    def test_selected_snapshot_missing_profile_rejected(self):
        for staged,revision in [(True,None),(False,'fixture-head')]:
            with self.subTest(staged=staged),patch.object(shared,'read_file',return_value=b'SurgeryProfile.Load()'),patch.object(shared.subprocess,'run',return_value=SimpleNamespace(returncode=1)):
                with self.assertRaises(ValueError):shared.surgery_parameters(staged,revision)
    def test_historical_snapshot_without_profile_is_allowed(self):
        with patch.object(shared,'read_file',return_value=b'legacy literal implementation'),patch.object(shared.subprocess,'run',return_value=SimpleNamespace(returncode=1)):
            self.assertEqual({},shared.surgery_parameters(False,'historical'))
    def test_profile_change_requires_version_and_snapshot_loader(self):
        previous=copy.deepcopy(self.doc);previous['parameters'][0]['rationale']+=' old'
        reads=[]
        def read(path,staged=False,revision=None):
            reads.append((path,staged,revision))
            if path.endswith(('SurgeryWorld.cs','SutureClosure.cs','SutureSkinBridge.cs')):return self.world
            if path.endswith('validate_profile.py'):return (ROOT/path).read_bytes()
            return json.dumps(previous if revision=='fixture-base' else self.doc).encode()
        with patch.object(shared,'read_file',side_effect=read),patch.object(shared.subprocess,'run',return_value=SimpleNamespace(returncode=0)):
            with self.assertRaises(ValueError):shared.surgery_parameters(False,'fixture-head','fixture-base')
        self.assertIn(('tools/ct_splenectomy/validate_profile.py',False,'fixture-head'),reads)
    def test_cross_registry_collision_rejected(self):
        with patch.object(sys,'argv',['validator','--registry-only']),patch.object(shared,'read_file',return_value=b'{}'),patch.object(shared,'validate_registry',return_value={'surgery.collision':{}}),patch.object(shared,'render_parameters',return_value={}),patch.object(shared,'batch_parameters',return_value={}),patch.object(shared,'surgery_parameters',return_value={'surgery.collision':{}}):
            with self.assertRaises(ValueError):shared.main()
    def test_unknown_ledger_reference_rejected(self):
        raw=b'input = 3'
        ledger={'files':[{'path':'fixture.py','sha256':shared.normalized_hash(raw),'literals':shared.numeric_literals(raw),'classification':'registry_consumer','reason':'fixture','parameterIds':['surgery.missing']} ]}
        with patch.object(shared,'read_file',side_effect=[json.dumps(ledger).encode(),raw]):
            with self.assertRaises(ValueError):shared.validate_changes(['fixture.py'],True,validate_profile(self.doc))

if __name__=='__main__':unittest.main()
