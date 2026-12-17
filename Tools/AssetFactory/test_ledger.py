from ledger import reserve,submitted,settle,resume
import sqlite3,sys

def rejected(fn,*args):
    try: fn(*args)
    except ValueError: return
    raise AssertionError("expected refusal")

db=sqlite3.connect(':memory:')
sqlite3.connect('file:'+sys.argv[1]+'?mode=ro',uri=True).backup(db)
pilot='Redweir_UNI-01_HeronFountain'
mira='Redweir_MiraBooth_ReferenceBackup'
keys=dict(db.execute('select id,job from assets'))
assert len(keys)==85
approved={k:65 for k in keys.values()}
for a in (mira,pilot):
    db.execute("update jobs set state='HOLD',spent=0 where key=?",(keys[a],))
db.commit()
rejected(reserve,db,mira,[0,0,0],approved,10)
rejected(reserve,db,pilot,[65,1,0],approved,10)
rejected(reserve,db,pilot,[60,0,0],{},10)
key=reserve(db,pilot,[60,0,0],approved,10)
assert (key,None,'DISPATCHING') in resume(db)
rejected(reserve,db,pilot,[60,0,0],approved,10,True)
submitted(db,key,'fixture-1')
rejected(reserve,db,'Redweir_Residential_001',[60,0,0],approved,1)
rejected(settle,db,'fixture-1','UNKNOWN',0)
settle(db,'fixture-1','FAILED',5)
rejected(reserve,db,pilot,[60,5,0],approved,10,True)
reserve(db,pilot,[60,0,0],approved,10,True)
submitted(db,key,'fixture-2')
settle(db,'fixture-2','SUCCEEDED',60)
rejected(settle,db,'fixture-2','SUCCEEDED',60)
assert db.execute('select spent from jobs where key=?',(key,)).fetchone()==(65,)
print('In-memory fixtures passed: approval, reuse, budget, interruption, concurrency, retry, settlement')