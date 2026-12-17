"""Offline tests only, no MCP credentials or live state."""
import json
import hashlib
import sqlite3
import struct
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch
import cloud


class Tests(unittest.TestCase):
    def setUp(self):
        location = tempfile.TemporaryDirectory()
        self.addCleanup(location.cleanup)
        root = Path(location.name)
        self.src = root/'fixture.png'
        self.src.write_bytes(b'fixture')
        sha = hashlib.sha256(self.src.read_bytes()).hexdigest()
        self.key = hashlib.sha256((sha+'{}').encode()).hexdigest()
        p = patch.object(cloud, 'SHA', sha)
        p.start()
        self.addCleanup(p.stop)
        self.db = sqlite3.connect(root/'test.sqlite')
        self.addCleanup(self.db.close)
        self.db.executescript("""
            create table jobs(key text primary key, state text default 'HOLD', task text unique,
                generation integer,texture integer,export integer,spent integer,settings text);
            create table assets(id text, job text, sha text, review text);
            create table attempts(key text,task text unique,state text,spent integer);
        """)
        with self.db:
            self.db.execute("insert into jobs(key,settings) values(?,'{}')", (self.key,))
            self.db.execute("insert into assets values(?,?,?,'')",(cloud.PILOT,self.key,sha))
        self.api = Mock()
        self.api.generate.return_value = 'gen'
        self.api.export.return_value = 'exp'
        self.api.poll.side_effect = lambda t: dict(task_id=t, status='success',
                                                   model_ids=['asset'], export_id='glb')
        self.account = dict(owner='mock',private=True,commercial=True,reconciled=True,
                            active=0,capacity=1,balance=6540,costs=[30,30,0])
        self.args = self.src,'mock',[30,30,0],{'family':'mock'}
        identity = hashlib.sha256(json.dumps([self.key,*self.args[1:]],sort_keys=True).encode()).hexdigest()
        self.w = cloud.Worker(self.db,self.api,lambda _: self.account,
                              lambda tid: 60 if tid=='gen' else 0, root,{identity:65})
        doc = json.dumps(dict(asset=dict(version='2.0'),meshes=[{}],buffers=[dict(byteLength=4)])).encode()
        doc += b' ' * (-len(doc)%4)
        self.glb = struct.pack('<4sIII4s',b'glTF',2,len(doc)+32,len(doc),b'JSON')+doc+struct.pack('<I4sI',4,b'BIN\0',1)

    def test_resume(self):
        key = self.w.start(*self.args)
        self.assertRaises(ValueError,self.w.start,*self.args)
        self.assertEqual('READY',self.w.advance(key))
        self.assertEqual('POLL_EXPORT',self.w.advance(key))
        self.assertEqual('DOWNLOAD',self.w.advance(key))
        self.api.download.return_value = self.glb[:-1]
        self.assertRaises(ValueError,self.w.advance,key)
        self.api.download.return_value = self.glb
        self.assertEqual('VERIFIED',self.w.advance(key))
        self.assertEqual('VERIFIED',self.w.advance(key))
        self.api.generate.assert_called_once()
        self.api.export.assert_called_once()
        self.assertEqual((60,),self.db.execute('select spent from jobs').fetchone())

    def test_timeout(self):
        self.api.generate.side_effect = TimeoutError()
        self.assertRaises(TimeoutError,self.w.start,*self.args)
        self.api.find.return_value=None
        self.assertEqual('ADMISSION_UNCONFIRMED',self.w.advance(self.key))
        self.assertRaises(ValueError,self.w.start,*self.args)
        self.api.find.return_value='known'
        self.assertEqual('POLL',self.w.advance(self.key))
        self.w.charge=lambda tid: None
        self.assertEqual('AWAIT_RECEIPT',self.w.advance(self.key))
        self.api.generate.assert_called_once()
        self.api.export.assert_not_called()

    def test_schema(self):
        schemas = Path(__file__).resolve().parents[2]/'Builds/AssetFactory/tripo-tools.json'
        if not schemas.is_file():
            self.skipTest('Studio tools/list capture unavailable')
        call = Mock()
        api = cloud.Studio(call, json.loads(schemas.read_text(encoding='utf-8-sig')), set())
        api.transfer=Mock(return_value=b'dummy')
        call.side_effect=[
            {'upload_grant':dict(expire_time='2100-01-01T00:00:00Z',required_headers={},
                                 object_key='object',upload_url='mock')},
            dict(idempotency_key='key',task=dict(task_id='gen')),
            dict(found=True,task=dict(task_id='gen',status='submit')),
            dict(task=dict(task_id='gen',status='success',model_ids=['m'])),
            dict(idempotency_key='key-export',task=dict(task_id='exp')),
            dict(found=True,task=dict(task_id='exp',status='submit')),
            dict(export=dict(export_id='file',source_model_id='m',task_id='exp',format='glb',download_url='url'))
        ]
        options=dict(family='hd',model_version='v3.5-20261108',texture=True,
                     geometry_quality='detailed',texture_quality='standard',pbr=True)
        self.assertEqual('gen',api.generate(b'\x89PNG\r\n\x1a\n',options,'key'))
        self.assertEqual('gen',api.find('SUBMITTING','key'))
        self.assertEqual('success',api.poll('gen')['status'])
        self.assertEqual('exp',api.export('m','key-export'))
        self.assertEqual('exp',api.find('EXPORTING','key-export'))
        self.assertEqual(b'dummy',api.download('file','m','exp'))

    def test_gates(self):
        for name,bad in [('private',False),('active',1),('commercial',False),
                         ('balance',1059),('owner','other'),('reconciled',False)]:
            with patch.dict(self.account,{name:bad}):
                self.assertRaises(ValueError,self.w.start,*self.args)
        self.w.approval={}
        self.assertRaises(ValueError,self.w.start,*self.args)
        self.api.generate.assert_not_called()

    def test_unconfirmed_failure(self):
        key=self.w.start(*self.args)
        self.api.poll.side_effect=lambda tid: dict(task_id=tid,status='timeout')
        self.assertEqual('POLL',self.w.advance(key))
        self.api.poll.side_effect=lambda tid: dict(task_id=tid,status='failed')
        self.assertEqual('FAILED',self.w.advance(key))
        self.assertRaises(ValueError,self.w.start,*self.args)
        self.api.export.assert_not_called()


if __name__ == '__main__':
    unittest.main()
