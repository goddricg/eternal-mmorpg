"""One-time offline migration. Use on the same D: volume with factory workers stopped."""
from pathlib import Path
import sqlite3,os,hashlib,json,datetime
from contextlib import closing

def verify(c):
    if c.execute("pragma integrity_check").fetchall()!=[('ok',)]:raise ValueError('Integrity')
    if c.execute("select state,count(*) from jobs group by state").fetchall()!=[('HOLD',84),('REUSED',1)]:raise ValueError("Reconcile tasks first")
    if c.execute("select count(*), count(distinct sha),count(distinct batch) from assets").fetchone()!=(85,85,7):raise ValueError('Count')
    return hashlib.sha256('\n'.join(c.iterdump()).encode()).hexdigest()

if __name__=='__main__':
    old=Path('Builds/AssetFactory/registry.sqlite').resolve(strict=True)
    dest=Path('D:/EternalAssetFactory/Redweir/registry.sqlite')
    snap=dest.parents[1]/'Recovery'/('before-v11-'+datetime.datetime.now().strftime('%Y%m%dT%H%M%S')+'.sqlite.bak')
    snap.parent.mkdir(parents=True,exist_ok=True)
    dest.parent.mkdir(parents=True,exist_ok=True)
    if old.drive!=dest.drive or dest.exists() or snap.exists():raise ValueError('Refuse overwrite')
    with closing(sqlite3.connect(old.as_uri()+'?mode=rw',uri=True,timeout=0)) as db:
        db.execute('pragma locking_mode=EXCLUSIVE')
        db.execute('begin exclusive')
        db.commit()
        before=verify(db)
        with closing(sqlite3.connect(snap)) as backup:
            db.backup(backup)
            if verify(backup)!=before:raise ValueError('Backup')
        if db.execute('pragma journal_mode=delete').fetchone()[0]!='delete':raise ValueError('Journal mode')
    old.rename(dest)
    with closing(sqlite3.connect(dest.as_uri()+'?mode=rw',uri=True)) as c:
        if verify(c)!=before:raise ValueError('Moved database')
        with c:
            c.execute('create table deployments(asset text primary key, source_task text, model_id text, prefab text, state text, master_sha text)')
            c.execute("""insert into deployments select id,task,NULL,model,'PREFAB_REVIEW',? from assets join jobs on job=key where state='REUSED'""",('a33e95a155e975698b58199023283166261356ab1dd05cb8129c250961d962cb',))
    with closing(sqlite3.connect(dest.as_uri()+'?mode=ro',uri=True)) as c:
        print(json.dumps(dict(snapshot=str(snap),live=str(dest),preMigrationDigest=before,afterDigest=verify(c),assets=85,hold=84,reused=1,oldExists=old.exists()),indent=2))
