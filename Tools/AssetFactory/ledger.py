"""Provider-independent dispatch ledger. Never auto-resubmit interrupted requests."""
import sqlite3
from contextlib import contextmanager

@contextmanager
def transaction(db):
    with db:
        db.execute('BEGIN IMMEDIATE')
        yield

def reserve(db, asset, costs, approval, concurrency, retry=False, *, persist=None):
    """approval maps SAN-approved job hashes to cumulative caps, including failed attempts."""
    if len(costs)!=3 or any(type(c)!=int or c<0 for c in costs):
        raise ValueError("Generation/texture/export quotes required")
    with transaction(db):
        key,state,spent=db.execute('''select job,state,coalesce(spent,0) from assets join jobs on job=key
            where id=?''',(asset,)).fetchone()
        if db.execute("select 1 from assets where job=? and review like '%REUSE ONLY%'",(key,)).fetchone():
            raise ValueError("Existing model only")
        if state!=('FAILED' if retry else 'HOLD') or key not in approval or sum(costs)+spent>approval[key]:
            raise ValueError("Unapproved, duplicate or over budget")
        if db.execute("select count(*) from jobs where state in ('DISPATCHING','RUNNING')").fetchone()[0]>=concurrency:
            raise ValueError("Account capacity")
        db.execute("update jobs set state='DISPATCHING',task=NULL,generation=?,texture=?,export=? where key=?",(*costs,key))
        if persist: persist(db,key)
    return key

def submitted(db,key,task, *, persist=None):
    if not task: raise ValueError('Missing provider task')
    with transaction(db):
        if not db.execute("update jobs set state='RUNNING',task=? where key=? and state='DISPATCHING'",(task,key)).rowcount:
            raise ValueError("Unexpected state")
        db.execute("insert into attempts values(?,?,'RUNNING',NULL)",(key,task))
        if persist: persist(db)

def settle(db,task,status,spent, *, persist=None):
    if status not in ('FAILED','SUCCEEDED') or type(spent)!=int or spent<0: raise ValueError('Unconfirmed result')
    with transaction(db):
        if not db.execute("update jobs set state=?,spent=coalesce(spent,0)+? where task=? and state='RUNNING'",(status,spent,task)).rowcount:
            raise ValueError('Unknown or closed task')
        db.execute("update attempts set state=?,spent=? where task=?",(status,spent,task))
        if persist: persist(db)

def resume(db):
    return db.execute("select key,task,state from jobs where state in ('DISPATCHING','RUNNING','SUCCEEDED')").fetchall()
