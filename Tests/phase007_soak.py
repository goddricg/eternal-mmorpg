"""Phase 007-QA Multi-Client Continuous Stability & Soak Test.

Exercises 6 concurrent clients performing continuous movement, combat, EXP progression,
loot ownership/protection, ground pickup into 200-slot inventory, death/respawn recovery,
and periodic SQLite integrity + telemetry checks on loopback port 47782.

Usage: python -B Tests/phase007_soak.py --duration 300 --clients 6
"""
import argparse
import contextlib
import re
import sqlite3
import tempfile
import time
from pathlib import Path
import combat_fixture as fx


def sql(query: str, db_path: Path):
    with contextlib.closing(sqlite3.connect(db_path)) as conn:
        rows = conn.execute(query).fetchall()
        conn.commit()
        return rows


def parse_metrics(line: str):
    out = {}
    for tok in line.split():
        if "=" in tok:
            k, v = tok.split("=", 1)
            out[k] = v
    return out


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--duration", type=int, default=300, help="Soak duration in seconds (default 300s)")
    parser.add_argument("--clients", type=int, default=6, help="Concurrent simulated clients (default 6)")
    args = parser.parse_args()

    fx.addr = ("127.0.0.1", 47782)
    folder = fx.root / "phase007qa-soak"
    folder.mkdir(exist_ok=True)
    run = Path(tempfile.mkdtemp(dir=folder))
    db_path = run / "soak.db"
    log_path = run / "soak_server.log"

    flags = [
        "--attack-interval-ms", "120",
        "--monster-attack-interval-ms", "450",
        "--monster-respawn-ms", "300",
        "--loot-protect-ms", "1500",
        "--loot-lifetime-ms", "5000",
        "--autosave-ms", "250",
        "--inventory-slots", "200",
        "--monster-seed", "77",
    ]
    proc, out = fx.start_server(db_path, log_path, flags)
    clients = []
    cids = []
    total_pickups_sent = 0
    metric_samples = []

    try:
        for i in range(args.clients):
            c = fx.CombatClient(f"soak_{i}")
            cid = c.register_and_enter(f"soak_user_{i}", "Pass_007qa", f"SoakHero{i}")
            c.cross_to_map_b()
            c.send("GET_EXP")
            c.drain_for(0.05)
            clients.append(c)
            cids.append(cid)

        t_start = time.perf_counter()
        next_metric = t_start + 15.0
        next_step = t_start
        next_ping = t_start + 2.0
        req_seq = 0

        while time.perf_counter() - t_start < args.duration:
            assert proc.poll() is None, f"Server exited prematurely with code {proc.poll()}"
            now = time.perf_counter()

            for i, c in enumerate(clients):
                c.drain_available()
                assert c.inv_rev_monotonic, f"{c.name} non-monotonic inventory revision"
                # Keep client test history lists bounded during long soak runs
                for attr in (
                    "damage_events",
                    "loot_spawn_events",
                    "loot_despawn_events",
                    "despawn_events",
                    "exp_events",
                    "pickup_ok_events",
                    "pickup_err_events",
                ):
                    lst = getattr(c, attr)
                    if len(lst) > 100:
                        del lst[:-20]
                if c.is_dead:
                    c.send("RESPAWN")
                    c.drain_for(0.05)
                elif c.map_id == "Map_A":
                    c.send(f"MOVE Map_A {c.gen} 4.5 0")

            if now >= next_ping:
                for c in clients:
                    c.send("PING")
                next_ping = now + 2.5

            if now >= next_step:
                for i, c in enumerate(clients):
                    if c.map_id != "Map_B" or c.is_dead:
                        continue
                    # Pick up reachable loot when owned or unlocked; otherwise hunt nearest monster
                    claimed_try = False
                    for lid, loot in list(c.loot.items())[:2]:
                        if loot["is_public"] or loot["owner_id"] == cids[i]:
                            if fx.dist2d(c.pos, (loot["x"], loot["z"])) <= 1.55:
                                req_seq += 1
                                c.send(f"PICKUP {lid} s{i}_{req_seq}")
                                total_pickups_sent += 1
                            else:
                                c.send(f"MOVE Map_B {c.gen} {loot['x']:.2f} {loot['z']:.2f}")
                            claimed_try = True
                            break
                    if not claimed_try and c.monsters:
                        mids = sorted(c.monsters.keys())
                        mid = mids[i % len(mids)]
                        c.send(f"ATTACK {mid} {c.monsters[mid]['gen']}")
                next_step = now + 0.35

            if now >= next_metric:
                proc.stdin.write(b"metrics\n")
                proc.stdin.flush()
                time.sleep(0.1)
                lines = [ln for ln in log_path.read_text(encoding="utf-8", errors="replace").splitlines() if "METRICS " in ln]
                if lines:
                    parsed = parse_metrics(lines[-1])
                    metric_samples.append(parsed)
                    print(
                        f"SOAK t={int(now - t_start)}s ticks={parsed.get('ticks')} "
                        f"avg={parsed.get('tick_avg_ms')}ms p95={parsed.get('tick_p95_ms')}ms "
                        f"p99={parsed.get('tick_p99_ms')}ms max={parsed.get('tick_max_ms')}ms "
                        f"over={parsed.get('tick_overruns')} mem={parsed.get('mem_mb')}MB "
                        f"q={parsed.get('max_queue_depth')} drops={parsed.get('slow_drops')} "
                        f"pickups={parsed.get('pickups')}"
                    )
                next_metric = now + 30.0

            time.sleep(0.02)

        # Final metric capture before shutdown
        proc.stdin.write(b"metrics\n")
        proc.stdin.flush()
        time.sleep(0.2)
    finally:
        for c in clients:
            c.close()
        fx.stop_server(proc, out)

    srv_text = log_path.read_text(encoding="utf-8", errors="replace")
    assert "Exception" not in srv_text and "Unhandled" not in srv_text, "Server exception found in soak log"

    # Verify DB structural invariants post-soak
    assert sql("PRAGMA integrity_check", db_path) == [("ok",)]
    assert sql("PRAGMA foreign_key_check", db_path) == []
    assert sql("SELECT COUNT(*) FROM character_inventory WHERE quantity <= 0 OR quantity > 99", db_path) == [(0,)]
    assert sql(
        "SELECT COUNT(*) FROM loot_claims c LEFT JOIN world_loot w ON c.loot_id = w.loot_id "
        "WHERE w.loot_id IS NULL OR w.state != 'CLAIMED'",
        db_path,
    ) == [(0,)]
    assert sql(
        "SELECT COUNT(*) FROM ("
        "  SELECT run_id, entity, generation FROM reward_receipts "
        "  GROUP BY run_id, entity, generation HAVING COUNT(*) > 1"
        ")",
        db_path,
    ) == [(0,)], "Duplicate reward_receipts per (run_id, entity, generation)"
    assert sql(
        "SELECT COUNT(*) FROM ("
        "  SELECT run_id, outcome_id, character_id FROM reward_shares "
        "  GROUP BY run_id, outcome_id, character_id HAVING COUNT(*) > 1"
        ")",
        db_path,
    ) == [(0,)], "Duplicate reward_shares per participant"
    assert sql(
        "SELECT COUNT(*) FROM ("
        "  SELECT run_id, entity, generation FROM loot_outcomes "
        "  GROUP BY run_id, entity, generation HAVING COUNT(*) > 1"
        ")",
        db_path,
    ) == [(0,)], "Duplicate loot_outcomes per (run_id, entity, generation)"
    assert sql("SELECT COALESCE(MAX(level), 1) FROM character_stats", db_path)[0][0] < 99, (
        "Unexpected level cap reached during soak"
    )

    final_metrics = parse_metrics([ln for ln in srv_text.splitlines() if "METRICS " in ln][-1])
    mem_start = metric_samples[0].get("mem_mb") if metric_samples else final_metrics.get("mem_mb")
    mem_end = final_metrics.get("mem_mb")
    mem_peak = max((float(s.get("mem_mb", 0.0)) for s in metric_samples), default=float(mem_end or 0.0))
    net_q_max = max((int(s.get("max_queue_depth", 0)) for s in metric_samples), default=int(final_metrics.get("max_queue_depth", 0)))
    reward_q_max = max((int(s.get("reward_queue_max", 0)) for s in metric_samples), default=int(final_metrics.get("reward_queue_max", 0)))
    inv_q_max = max((int(s.get("inv_queue_max", 0)) for s in metric_samples), default=int(final_metrics.get("inv_queue_max", 0)))
    assert int(final_metrics.get("slow_drops", "1")) == 0, f"Slow drops > 0: {final_metrics}"
    assert int(final_metrics.get("tick_overruns", "1")) == 0, f"Tick budget >50ms overruns: {final_metrics}"

    total_items = sql("SELECT COALESCE(SUM(quantity), 0) FROM character_inventory", db_path)[0][0]
    total_claims = sql("SELECT COALESCE(SUM(granted_quantity), 0) FROM loot_claims", db_path)[0][0]
    assert total_items == total_claims, f"Inventory total ({total_items}) != Claims total ({total_claims})"

    total_char_exp = sql(
        "SELECT COALESCE(SUM(50 * level * (level - 1) + exp), 0) FROM character_stats",
        db_path,
    )[0][0]
    total_share_exp = sql("SELECT COALESCE(SUM(amount), 0) FROM reward_shares", db_path)[0][0]
    total_receipts = sql("SELECT COUNT(*) FROM reward_receipts", db_path)[0][0]
    assert total_char_exp == total_share_exp, (
        f"Character cumulative EXP ({total_char_exp}) != Reward shares total ({total_share_exp})"
    )

    print(
        f"PASS SOAK duration={args.duration}s clients={args.clients} ticks={final_metrics.get('ticks')} "
        f"tick_avg={final_metrics.get('tick_avg_ms')}ms p95={final_metrics.get('tick_p95_ms')}ms "
        f"p99={final_metrics.get('tick_p99_ms')}ms max={final_metrics.get('tick_max_ms')}ms "
        f"overruns={final_metrics.get('tick_overruns')} mem_start={mem_start}MB mem_end={mem_end}MB "
        f"mem_peak={mem_peak:.2f}MB cpu={final_metrics.get('cpu_pct')}% "
        f"net_q_max={net_q_max} reward_q_max={reward_q_max} inv_q_max={inv_q_max} "
        f"pickups={final_metrics.get('pickups')} inv_items={total_items} claims={total_claims} "
        f"kills={total_receipts} char_exp={total_char_exp} share_exp={total_share_exp} "
        f"slow_drops={final_metrics.get('slow_drops')}"
    )


if __name__ == "__main__":
    main()
