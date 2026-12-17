"""Redweir production. One Windows writer. Never replay an uncertain submission."""
import csv, json, os, time, sys, msvcrt, shutil, subprocess, sqlite3, hashlib, re
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from cloud import Studio, verify, open_live, LIVE, PILOT, require
from ledger import transaction, submitted, settle
from studio_transport import Transport

ROOT=LIVE.parent
TOOLS=Path(__file__).resolve().parent
MAIN=TOOLS.parents[1]
RUN=ROOT/'Production'
OPTS=dict(family='hd',model_version='v3.5-20261108',geometry_quality='detailed',
          texture=True,texture_quality='standard',pbr=True,quad=False)
HOSTS={'tripo-data.s3.us-west-2.amazonaws.com','tripo-data.rg1.data.tripo3d.com'}
MIRA='Redweir_MiraBooth_ReferenceBackup'
FIRST='Redweir_UNI-02_AcademyHall'
def sha(b):return hashlib.sha256(b).hexdigest()

def queue(db):
    RUN.mkdir(exist_ok=True)
    if not db.execute("select 1 from sqlite_master where name='production'").fetchone():
        with sqlite3.connect(ROOT.parent/'Recovery'/('before12-'+str(time.time_ns())+'.sqlite.bak')) as snap:
            db.backup(snap)
            require(snap.execute('pragma integrity_check').fetchone()==('ok',),'backup')
        with transaction(db):
            db.execute("""create table production(id text primary key,identity text unique,stage text,
                 since real,model text,export_task text,export_id text,master text,err text,price integer,source_sha text)""")
            db.execute('create table stage_log(id text,stage text,ts real,elapsed real,code text)')
            rows=db.execute('select id,sha,state,job,source from assets join jobs on key=job').fetchall()
            require(len(rows)==85 and len(set(r[1] for r in rows))==85,'source count')
            for name,digest,state,key,src in rows:
                require(re.fullmatch('[A-Za-z0-9_-]+',name) and Path(src).stem==name,'name')
                stage={PILOT:'PLACED',MIRA:'REUSED'}.get(name,'QUEUED')
                require(state=={'PLACED':'SUCCEEDED','REUSED':'REUSED','QUEUED':'HOLD'}[stage],'reconcile')
                identity=sha(json.dumps([key,name,OPTS,'glb'],sort_keys=True).encode())
                db.execute('insert into production(id,identity,stage,since,source_sha) values(?,?,?,?,?)',(name,identity,stage,time.time(),digest))
    db.row_factory=sqlite3.Row
    return db

def change(db,r,stage,err=None,**fields):
    t=time.time()
    cols=dict(stage=stage,since=t,err=err,**fields)
    q='update production set '+','.join(k+'=?' for k in cols)+' where id=? and stage=?'
    require(db.execute(q,(*cols.values(),r['id'],r['stage'])).rowcount==1,'race')
    db.execute('insert into stage_log values(?,?,?,?,?)',(r['id'],stage,t,t-r['since'],err))

def rows(db):
    return db.execute("""select p.*,a.batch,a.job,j.task,j.state,j.spent,a.sha from production p
        join assets a using(id) join jobs j on j.key=a.job order by (p.id=?) desc,
        case a.batch when 2 then 1 when 3 then 2 else a.batch+2 end,p.id""",(FIRST,)).fetchall()

def budget(db):
    spent,held=db.execute("""select coalesce(sum(spent),0),coalesce(sum(case when state in
        ('DISPATCHING','RUNNING') then generation+texture+export else 0 end),0) from jobs""").fetchone()
    return spent,held

def start(db,api,r,limit):
    name=r['id']
    require(name not in (MIRA,PILOT) and r['stage']=='QUEUED' and r['state']=='HOLD','duplicate')
    require(not (ROOT/'Masters'/name).exists() and not (MAIN/'Client/Assets/TripoModels'/name).exists(),'existing')
    image=(ROOT/'sources'/r['sha']/(name+'.png')).read_bytes()
    require(sha(image)==r['sha']==r['source_sha'] and image.startswith(b'\x89PNG') and len(image)<=20971520,'source')
    with transaction(db):
        spent,held=budget(db)
        require(spent+held+60<=min(5540,limit) and 6540-spent-held-60>=1000,'cap')
        require(db.execute("update jobs set state='DISPATCHING',generation=45,texture=15,export=0 where key=? and state='HOLD' and task is null",(r['job'],)).rowcount==1,'duplicate')
        change(db,r,'SUBMITTING',price=60)
    tid=api.generate(image,OPTS,r['identity'])
    attach(db,r,tid,False)

def attach(db,r,tid,export):
    old=dict(r,stage='EXPORTING' if export else 'SUBMITTING',since=time.time())
    if export:
        with transaction(db):change(db,old,'POLL_EXPORT',export_task=tid)
    else:
        submitted(db,r['job'],tid,persist=lambda c:change(c,old,'SUBMITTED'))

def advance(db,api,r):
    stage=r['stage']
    if stage in ('SUBMITTING','EXPORTING'):
        exp=stage=='EXPORTING'
        tid=api.find(stage,r['identity']+('-export' if exp else ''))
        if tid:attach(db,r,tid,exp)
        else:
            with transaction(db):change(db,r,'EXCEPTION','UNKNOWN_DISPATCH')
    elif stage in ('SUBMITTED','GENERATING','POLL_EXPORT'):
        exp=stage=='POLL_EXPORT'
        tid=r['export_task'] if exp else r['task']
        t=api.poll(tid)
        require(t['task_id']==tid,'wrong task')
        if t['status']=='success':
            with transaction(db):
                if exp:change(db,r,'DOWNLOAD',export_id=t['export_id'])
                else:
                    require(t['model_version']==OPTS['model_version'],'version')
                    change(db,r,'GENERATED',model=t['model_ids'][0])
        elif t['status'] in ('fail','expire','cancel'):
            with transaction(db):change(db,r,'EXCEPTION','CHECK_RECEIPT_'+t['status'])
        elif stage=='SUBMITTED':
            with transaction(db):change(db,r,'GENERATING')
    elif stage=='GENERATED':
        with transaction(db):change(db,r,'EXPORTING')
        attach(db,r,api.export(r['model'],r['identity']+'-export'),True)
    elif stage=='DOWNLOAD':
        dest=ROOT/'Masters'/r['id']/'master.glb'
        dest.parent.mkdir(exist_ok=True)
        if not dest.exists():
            data=api.download(r['export_id'],r['model'],r['export_task'])
            expected=verify(data)
            tmp=dest.with_suffix('.part')
            tmp.write_bytes(data)
            require(verify(tmp.read_bytes())==expected,'disk')
            tmp.rename(dest)
        digest=verify(dest.read_bytes())
        with transaction(db):
            change(db,r,'DOWNLOADED',master=str(dest))
            db.execute('insert into deployments values(?,?,?,NULL,?,?)',(r['id'],r['task'],r['model'],'DOWNLOADED',digest))

def provider(t):
    require(t.auth=='oAuth','auth')
    api=Studio(t,t.tools,HOSTS)
    tasks=api.invoke('tripo_list_model_tasks',page_size=20)['tasks']
    # Match this personal account even after the original items move off page one.
    if not any(x['task_id']=='01a28256-9600-7c3c-b2b8-32f853a1d5f0' for x in tasks):
        require(api.poll('01a28256-9600-7c3c-b2b8-32f853a1d5f0')['model_ids']==['01a28257-5fca-7537-96f7-2f6fc6cec6fb'],'account')
    return api

def writejson(path,data):
    tmp=path.with_suffix('.tmp')
    tmp.write_text(json.dumps(data,indent=2),encoding='utf8')
    tmp.replace(path)

def status(db,mode,reason=None):
    data=rows(db)
    spent,held=budget(db)
    stages={s:sum(x['stage']==s for x in data) for s in set(x['stage'] for x in data)}
    errors={x['id']:x['err'] for x in data if x['err']}
    elapsed=max(1,time.time()-db.execute("select min(ts) from stage_log").fetchone()[0])
    count=sum(bool(x['model']) for x in data)
    proc=mode=='running'
    report=dict(total=len(data),reused=1,generated=count+1,optimized=2+sum((RUN/x['id']/'ready.json').exists() for x in data),
        imported=2+sum(x['stage'] in ('IMPORTED','VALIDATED','PLACED') and x['id']!=PILOT for x in data),
        placed=stages.get('PLACED',0)+stages.get('VALIDATED',0),validated=stages.get('VALIDATED',0),exceptions=errors,
        stages=stages,booked=spent,reserved=held,estimatedBalance=6540-spent-held,
        pid=os.getpid() if proc else None,activeWorkers=int(proc),heartbeat=time.time(),mode=mode,reason=reason,
        log=str(RUN/'status.json'),modelsPerHour=round(3600*count/elapsed,2),
        checkpoint=subprocess.check_output(['git','rev-parse','HEAD'],text=True).strip())
    writejson(RUN/'status.json',report)
    return report

def run():
    RUN.mkdir(exist_ok=True)
    lock=(RUN/'worker.lock').open('a+b')
    msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
    db=queue(open_live())
    failed={}
    mode='stopped'
    reason=None
    try:
        with Transport(dispatch=True) as t:
            api=provider(t)
            while not (RUN/'stop').exists():
                try:
                    report=status(db,'running')
                    active=api.invoke('tripo_list_active_model_tasks',page_size=20)['tasks']
                    current=rows(db)
                    known={x[k] for x in current for k in ('task','export_task') if x[k]}
                    external=any(x['task_id'] not in known for x in active)
                    quota=int((RUN/'window').read_text().strip())
                    require(1<=quota<=10,'window')
                    stages=('SUBMITTED','GENERATING','POLL_EXPORT','GENERATED','DOWNLOAD','SUBMITTING','EXPORTING')
                    jobs=[x for x in current if x['stage'] in stages]
                    pending=[x for x in current if x['stage']=='QUEUED']
                    backlog=sum(x['stage'] in ('DOWNLOADED','OPTIMIZED') for x in current)
                    slots=max(0,quota-max(len(active),len(jobs)))
                    if external or backlog>=18 or shutil.disk_usage(ROOT).free<30*1024**3 or (RUN/'pause').exists():
                        slots=0
                    if not jobs and (not pending or not slots):
                        reason='complete' if not pending else 'paused'
                        break
                    for r in jobs+pending[:slots]:
                        if (RUN/'stop').exists():break
                        name=r['id']
                        try:
                            if r['stage']=='QUEUED':
                                if (RUN/'pause').exists():continue
                                start(db,api,r,5540)
                            else:advance(db,api,r)
                            failed.pop(name,None)
                        except Exception as exc:
                            failed[name]=failed.get(name,0)+1
                            now=next(z for z in rows(db) if z['id']==name)
                            if now['stage'] in ('SUBMITTING','EXPORTING') and r['stage']!=now['stage']:
                                (RUN/'pause').touch()
                            if failed[name]>=3 or now['stage']=='QUEUED':
                                with transaction(db):change(db,now,'EXCEPTION',type(exc).__name__+'_'+now['stage'])
                            if isinstance(exc,(ConnectionError,TimeoutError,PermissionError)):raise
                        status(db,'running')
                    for _ in range(12):
                        if (RUN/'stop').exists():break
                        time.sleep(1)
                except Exception as exc:
                    reason=type(exc).__name__
                    mode='interrupted'
                    break
    finally:
        status(db,mode,reason)
        db.close()
        lock.close()

if __name__=='__main__':run()
