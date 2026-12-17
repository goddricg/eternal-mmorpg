"""Tripo Studio worker. No credentials or Developer API. Connect a schema-checked,
authenticated MCP call(name, arguments) returning normalized structured content.
Run advance() once per polling interval. A lost submit reply requires independent
Studio task reconciliation via idempotency lookup, never a second automatic submission.
"""
import hashlib
import json
import sqlite3
import struct
import urllib.request
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit

from ledger import transaction, reserve, submitted, settle

PILOT = 'Redweir_UNI-01_HeronFountain'
SHA = '5f70de4c98737bf4eb53dd9ea8e5d52a3f9cf4330ed6f815cbd86dccfa166e82'
LIVE = Path('D:/EternalAssetFactory/Redweir/registry.sqlite')
LIMIT = 512 * 1024 * 1024


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def open_live():
    # mode=rw refuses to create missing databases.
    db = sqlite3.connect(LIVE.as_uri() + '?mode=rw', uri=True)
    require(db.execute('pragma integrity_check').fetchall() == [('ok',)], 'Registry damaged')
    require(db.execute('select count(*) from assets').fetchone()[0] == 85, 'Registry drift')
    # Re-created, empty ledgers cannot authorize cloud submissions.
    require(db.execute("select count(*) from jobs where state='REUSED'").fetchone()[0], 'Reconcile registry')
    return db


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


class Studio:
    """Bind only after inspecting authenticated tools/list. No inferred free prices.
    options come from the reviewed provider schema, including private visibility.
    Trusted hosts must be exact signed storage hosts observed for this account.
    """
    def __init__(self, call, tools, hosts):
        self.call, self.tools, self.hosts = call, tools, hosts

    def invoke(self, name, **params):
        schema = self.tools[name]['inputSchema']
        require(set(schema.get('required', [])) <= set(params) <= set(schema['properties']),
                'Review Studio schema before continuing')
        return self.call(name, params)

    def transfer(self, url, data=None, headers=None):
        u = urlsplit(url)
        require(u.scheme == 'https' and u.hostname in self.hosts and not u.username
                and not u.password and u.port in (None, 443), 'Untrusted signed URL')
        req = urllib.request.Request(url, data, headers or {}, method='PUT' if data else 'GET')
        try:
            with urllib.request.build_opener(NoRedirect()).open(req, timeout=90) as r:
                require(r.status in (200, 201, 204), 'Unexpected response')
                return r.read(LIMIT + 1)
        except OSError:
            raise IOError('Signed transfer failed. Refresh the existing grant or export.') from None

    def find(self, stage, identity):
        operation = {'SUBMITTING':'tripo_image_to_model', 'EXPORTING':'tripo_export_model'}[stage]
        reply = self.invoke('tripo_get_model_task_by_idempotency_key',
                            creation_tool=operation, idempotency_key=identity)
        task = reply.get('task') or {}
        if not reply['found'] or reply.get('admission_unconfirmed') or task.get('status') == 'admitting':
            return None
        return task.get('task_id')

    def write(self, name, identity, **args):
        result = self.invoke(name, idempotency_key=identity, **args)
        require(result['idempotency_key'] == identity, 'Mismatched request identity')
        return result['task']['task_id']

    def generate(self, image, options, identity):
        require(not set(options).intersection({'image_id','image_key','idempotency_key'})
                and image.startswith(b'\x89PNG\r\n\x1a\n') and len(image) <= 20*1024*1024,
                'Expected a single PNG source')
        grant = self.invoke('tripo_create_image_upload_grant',
                            size_bytes=len(image), content_type='image/png')['upload_grant']
        require(datetime.fromisoformat(grant['expire_time'].replace('Z','+00:00')) > datetime.now(timezone.utc),
                'Expired grant')
        headers = {'Content-Type': 'image/png', **grant.get('required_headers', {})}
        self.transfer(grant['upload_url'], image, headers)
        return self.write('tripo_image_to_model', identity, image_key=grant['object_key'], **options)

    def poll(self, task):
        return self.invoke('tripo_get_model_task', task_id=task)['task']

    def export(self, model, identity):
        return self.write('tripo_export_model', identity, source_model_id=model, format='glb')

    def download(self, export, model, task):
        info = self.invoke('tripo_get_model_export', export_id=export)
        asset = info['export']
        require((asset['export_id'], asset['source_model_id'], asset['task_id'], asset['format']) ==
                (export, model, task, 'glb'), 'Mismatched export')
        return self.transfer(asset['download_url'], headers={"User-Agent":"EternalAssetFactory/1.2","Accept":"*/*"})


def verify(data):
    require(20 < len(data) <= LIMIT, 'Invalid file size')
    magic, version, length, size, kind = struct.unpack_from('<4sIII4s', data)
    require((magic, version, length, kind) == (b'glTF', 2, len(data), b'JSON')
            and 20 + size + 8 <= length, 'Incomplete GLB')
    doc = json.loads(data[20:20+size])
    n, tag = struct.unpack_from('<I4s', data, 20 + size)
    require(tag == b'BIN\x00' and n + size + 28 == length and n > 0
            and doc.get('meshes') and doc.get('asset', {}).get('version') == '2.0'
            and (len(doc['buffers']) == 1 or
                 (len(doc['buffers']) == 2 and 'EXT_meshopt_compression' in doc.get('extensionsRequired', [])
                  and doc['buffers'][1].get('extensions',{}).get('EXT_meshopt_compression',{}).get('fallback') is True
                  and 0 < doc['buffers'][1]['byteLength'] <= LIMIT))
            and 0 < doc['buffers'][0]['byteLength'] <= n
            and all('uri' not in row for row in doc['buffers'] + doc.get('images', [])),
            'Expected embedded model')
    return hashlib.sha256(data).hexdigest()


class Worker:
    """Single-flight pilot. For batch unlock, add a separate authorized scope.
    account() must freshly verify the account, entitlements and fixed quote
    for these exact options, returning integer costs and a stable account ID.
    charge(task) must use itemized settled charges, not balance deltas.
    """
    def __init__(self, db, studio, account, charge, folder, approval):
        self.db, self.api, self.account, self.charge = db, studio, account, charge
        self.folder, self.approval = Path(folder), approval
        db.execute("""CREATE TABLE IF NOT EXISTS cloud_pilot(
            job TEXT PRIMARY KEY, identity TEXT UNIQUE, owner TEXT, options TEXT,
            stage TEXT, remote_model TEXT, export_task TEXT UNIQUE, export_id TEXT,
            export_spent INTEGER, glb_hash TEXT)""")

    def check(self, owner, costs, options, key, required):
        a = self.account(options)
        require(owner and a['owner'] == owner and a['private'] is True and a['commercial'] is True
                and a['reconciled'] is True and a['capacity'] >= 1 and a['active'] == 0,
                'Verify account, privacy, commercial rights, capacity and ledger')
        require(tuple(a['costs']) == tuple(costs) and len(costs) == 3
                and all(type(c) is int and c >= 0 for c in costs), 'Quote changed')
        require(a['balance'] - required >= 1000 and 0 < sum(costs) <= 65, 'Credit reserve')
        identity = hashlib.sha256(json.dumps([key, owner, costs, options],
                                              sort_keys=True).encode()).hexdigest()
        require(sum(costs) <= self.approval.get(identity, 0), 'SAN approval required')
        return identity

    def start(self, source, owner, costs, options):
        image = Path(source).read_bytes()
        key, sha, config = self.db.execute(
            'select job,sha,settings from assets join jobs on key=job where id=?', (PILOT,)).fetchone()
        require(hashlib.sha256(image).hexdigest() == sha == SHA and
                hashlib.sha256((sha+config).encode()).hexdigest() == key, 'Source or settings drift')
        identity = self.check(owner, costs, options, key, sum(costs))
        def persist(db, reserved):
            require(reserved == key, 'Registry drift')
            db.execute("""insert into cloud_pilot(job,identity,owner,options,stage)
                values(?,?,?,?,'SUBMITTING')""", (key, identity, owner, json.dumps(options)))
        reserve(self.db, PILOT, costs, {key: sum(costs)}, 1, persist=persist)
        self.attach(key, self.api.generate(image, options, identity), 'SUBMITTING')
        return key

    def attach(self, key, task, stage):
        require(isinstance(task, str) and task, 'Missing remote task')
        if stage == 'SUBMITTING':
            submitted(self.db, key, task, persist=lambda db: self.transition(key, stage, 'POLL'))
        elif stage == 'EXPORTING':
            with transaction(self.db):
                self.transition(key, stage, 'POLL_EXPORT', export_task=task)
        else:
            raise ValueError('Cannot reconcile this stage')

    def transition(self, key, old, new, **fields):
        sql = 'UPDATE cloud_pilot SET stage=?' + ''.join(','+f+'=?' for f in fields)
        require(self.db.execute(sql+' WHERE job=? and stage=?',
                                (new, *fields.values(), key, old)).rowcount, 'State changed')

    def advance(self, key):
        db = self.db
        stage, owner, options, model, eid, etask, task, gen, tex, exp, spent, identity = db.execute(
            """select stage,owner,options,remote_model,export_id,export_task,task,
            generation,texture,export,spent,identity from cloud_pilot join jobs on key=job where job=?""",
            (key,)).fetchone()
        if stage in ('SUBMITTING','EXPORTING'):
            tid = self.api.find(stage, identity if stage == 'SUBMITTING' else identity+'-export')
            if not tid:
                return 'ADMISSION_UNCONFIRMED'
            self.attach(key, tid, stage)
            return 'POLL' if stage == 'SUBMITTING' else 'POLL_EXPORT'
        if stage in ('POLL', 'POLL_EXPORT'):
            tid = task if stage == 'POLL' else etask
            t = self.api.poll(tid)
            require(t['task_id'] == tid, 'Wrong task ID')
            status = t['status'].upper()
            if status == 'ADMITTING':
                return 'ADMISSION_UNCONFIRMED'
            if status not in ('FAILED', 'SUCCEEDED', 'SUCCESS', 'FAIL', 'EXPIRE', 'CANCEL'):
                return stage
            fee = self.charge(tid)
            if fee is None:
                return 'AWAIT_RECEIPT'
            require(type(fee) is int and fee >= 0, 'Invalid receipt')
            ok = status in ('SUCCEEDED','SUCCESS')
            if stage == 'POLL':
                model = t['model_ids'][0] if ok else None
                target = 'READY' if ok else status
                settle(db, tid, 'SUCCEEDED' if ok else 'FAILED', fee,
                       persist=lambda d: self.transition(key, stage, target, remote_model=model))
            else:
                target = 'DOWNLOAD' if ok else 'EXPORT_'+status
                with transaction(db):
                    self.transition(key, stage, target, export_spent=fee,
                                    export_id=t['export_id'] if ok else None)
                    db.execute('update jobs set spent=spent+? where key=?', (fee, key))
            return target
        if stage == 'READY':
            self.check(owner, (gen, tex, exp), json.loads(options), key, exp)
            require(spent <= gen+tex and model, 'Charge exceeds authorization or missing model')
            with transaction(db):
                self.transition(key, stage, 'EXPORTING')
            self.attach(key, self.api.export(model, identity+'-export'), 'EXPORTING')
            return 'POLL_EXPORT'
        if stage == 'DOWNLOAD':
            data = self.api.download(eid, model, etask)
            digest = verify(data)
            self.folder.mkdir(parents=True, exist_ok=True)
            dest = self.folder / (key+'.glb')
            tmp = dest.with_suffix('.part')
            with transaction(db):
                if dest.exists():
                    require(verify(dest.read_bytes()) == digest, 'Existing artifact differs')
                else:
                    tmp.write_bytes(data)
                    require(verify(tmp.read_bytes()) == digest, 'Disk verification failed')
                    tmp.replace(dest)
                self.transition(key, stage, 'VERIFIED', glb_hash=digest)
            return 'VERIFIED'
        return stage
