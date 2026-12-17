"""Record Unity import receipts. Reconcile a fixed-price cohort against a fresh Studio balance."""
from production import *

def collect(db):
    for r in rows(db):
        if r['stage']!='OPTIMIZED':continue
        d=RUN/r['id']
        if (d/'import-error.txt').exists():
            with transaction(db):change(db,r,'EXCEPTION','UNITY_IMPORT')
        elif (d/'imported.txt').exists():
            path=(d/'imported.txt').read_text(encoding='utf-8-sig')
            require(path==f"Assets/TripoModels/{r['id']}/{r['id']}.prefab" and (MAIN/'Client'/path).is_file(),'missing prefab')
            with transaction(db):
                change(db,r,'IMPORTED')
                db.execute("update deployments set state='IMPORTED',prefab=? where asset=?",(path,r['id']))
                db.execute("update jobs set model=? where key=?",(path,r['job']))

def reconcile(db,balance):
    # A live balance check is required. Include other in-flight holds in the equality check.
    with transaction(db):
        spent,held=budget(db)
        require(6540-spent-held==balance and balance>=1000 and spent+held<=5540,'receipt mismatch')
        for r in rows(db):
            if r['state']!='RUNNING' or not r['model'] or not r['export_id']:continue
            require(r['task'] and r['price']==60 and r['master'],'not downloaded')
            require(db.execute("update jobs set state='SUCCEEDED',spent=60 where key=? and state='RUNNING' and spent is null",(r['job'],)).rowcount==1,'already settled')
            require(db.execute("update attempts set state='SUCCEEDED',spent=60 where task=? and state='RUNNING'",(r['task'],)).rowcount==1,'attempt')
        db.execute('insert into stage_log values(?,?,?,?,?)',('STUDIO','BALANCE',time.time(),0,str(balance)))

def export(db):
    for table,sql in [('queue','select p.id,batch,stage,source_sha,task,p.model as model_id,export_task,export_id,spent,price,master,j.model as prefab,err from production p join assets a using(id) join jobs j on j.key=a.job order by batch,id'),('credits','select task,state,spent,generation,texture,export from jobs where task is not null')]:
        with (RUN/(table+'.csv')).open('w',encoding='utf-8-sig',newline='') as f:
            c=db.execute(sql)
            w=csv.writer(f)
            w.writerow([k[0] for k in c.description])
            w.writerows(c)

if __name__=='__main__':
    db=queue(open_live())
    if sys.argv[1:]==['watch']:
        lock=(RUN/'receipts.lock').open('a+b')
        msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        while not (RUN/'stop-local').exists():
            collect(db)
            if all(r['stage'] in ('IMPORTED','REUSED','PLACED','VALIDATED','EXCEPTION') for r in rows(db)):break
            time.sleep(6)
    else:
        collect(db)
        if len(sys.argv)==2:reconcile(db,int(sys.argv[1]))
    export(db)
    print(budget(db))
