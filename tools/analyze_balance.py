#!/usr/bin/env python3
"""시뮬레이터 배치 JSON을 클래스·정책 집계로 만든다.

측정되지 않은 값(카드별 피해, 직접 피해, 회복, 토큰 소환, 부활)은 0으로 바꾸지 않는다.
순 HP는 누적 피해가 아니므로 D-14 판정은 하지 않는다.
"""
import csv
import json
import sys
from collections import defaultdict
from pathlib import Path

UNCOLLECTED = (
    "directDamage",
    "heal",
    "cardDamage",
    "tokenSummons",
    "revives",
)
KNOWN_STATUS = ("ScopeCompleted", "RunVictory", "Defeat", "Stopped")
NODES_PER_FLOOR = 9


def load_documents(paths):
    runs = []
    for path in paths:
        data = json.loads(Path(path).read_text(encoding="utf-8"))
        if "runs" in data:
            requested = data.get("policy") or "nec-bot"
            scope = data.get("scope")
            max_floor = data.get("maxFloor")
            seed_start = data.get("seedStart")
            count = data.get("count")
            items = data["runs"]
        else:
            requested = data.get("policy") or "nec-bot"
            scope = data.get("scope")
            max_floor = data.get("maxFloor")
            seed_start = data.get("seed")
            count = 1
            items = [data]
        for item in items:
            item["_requestedPolicy"] = requested
            item["_fileScope"] = scope
            item["_fileMaxFloor"] = max_floor
            item["_fileSeedStart"] = seed_start
            item["_fileCount"] = count
            item["_source"] = str(path)
            runs.append(item)
    return runs


def status_of(run):
    return run.get("status") or "Error"


def is_error(run):
    return status_of(run) not in KNOWN_STATUS


def run_body(run):
    body = run.get("run") or {}
    return body


def reached_floor(run, floor):
    """그 층의 전투를 했거나, 범위 완료·승리가 그 층을 포함한다."""
    if any((b.get("floor") or 0) >= floor for b in run.get("battles") or []):
        return True
    if status_of(run) == "ScopeCompleted":
        return floor <= (run.get("_fileMaxFloor") or run.get("maxFloor") or 0)
    if status_of(run) == "RunVictory":
        return floor <= 5
    return (run_body(run).get("floorReached") or 0) >= floor and floor > 0


def cleared_floor(run, floor):
    if status_of(run) == "RunVictory":
        return floor <= 5
    if status_of(run) == "ScopeCompleted":
        return floor <= (run.get("_fileMaxFloor") or run.get("maxFloor") or 0)
    return (run_body(run).get("nodesCompleted") or 0) >= floor * NODES_PER_FLOOR


def key_of(run):
    return (
        run.get("_requestedPolicy") or "",
        run.get("policy") or "",
        run.get("classId") or "",
        run.get("_fileScope") or run.get("scope") or "",
        run.get("_fileMaxFloor") if run.get("_fileMaxFloor") is not None else run.get("maxFloor"),
    )


def mean(values):
    if not values:
        return None
    return sum(values) / len(values)


def num(value):
    if value is None:
        return ""
    return format(value, ".6f").rstrip("0").rstrip(".") if isinstance(value, float) else str(value)


def clear_band(rate, applicable):
    if not applicable or rate is None:
        return ""
    if rate < 0.30:
        return "low"
    if rate > 0.45:
        return "high"
    return "inside"


def metrics_battles(run):
    metrics = run.get("metrics")
    if not metrics:
        return []
    return metrics.get("battles") or []


def owned_relics(run):
    metrics = run.get("metrics")
    if not metrics or "ownedRelics" not in metrics:
        return None
    return list(metrics.get("ownedRelics") or [])


def aggregate(runs):
    groups = defaultdict(list)
    for run in runs:
        groups[key_of(run)].append(run)
    class_rows = []
    floor_rows = []
    node_rows = []
    kind_rows = []
    card_rows = []
    relic_rows = []
    for key in sorted(groups, key=lambda item: tuple("" if part is None else str(part) for part in item)):
        requested, resolved, class_id, scope, max_floor = key
        items = groups[key]
        class_rows.append(class_row(requested, resolved, class_id, scope, max_floor, items))
        floor_rows.extend(floor_table(requested, resolved, class_id, scope, max_floor, items))
        node_rows.extend(node_table(requested, resolved, class_id, items))
        kind_rows.extend(kind_table(requested, resolved, class_id, items))
        card_rows.extend(card_table(requested, resolved, class_id, items))
        relic_rows.extend(relic_table(requested, resolved, class_id, items))
    return {
        "runs": len(runs),
        "classPolicy": class_rows,
        "floors": floor_rows,
        "nodes": node_rows,
        "kinds": kind_rows,
        "cards": card_rows,
        "relics": relic_rows,
        "d14": "판정불가",
        "uncollected": list(UNCOLLECTED),
    }


def class_row(requested, resolved, class_id, scope, max_floor, items):
    n = len(items)
    victories = sum(1 for run in items if status_of(run) == "RunVictory")
    completed = sum(1 for run in items if status_of(run) == "ScopeCompleted")
    defeats = sum(1 for run in items if status_of(run) == "Defeat")
    stopped = sum(1 for run in items if status_of(run) == "Stopped")
    errors = sum(1 for run in items if is_error(run))
    applicable = scope == "floor" and max_floor == 5
    rate = (victories / n) if applicable and n else None
    reasons = defaultdict(int)
    for run in items:
        if status_of(run) in ("Defeat", "Stopped", "Error") or is_error(run):
            reasons[run.get("reason") or status_of(run)] += 1
    battles = [b for run in items for b in (run.get("battles") or [])]
    turn30 = sum(1 for b in battles if b.get("outcome") == "Defeat" and (b.get("turns") or 0) >= 30)
    otk = sum(1 for b in battles if b.get("outcome") == "Victory" and (b.get("turns") or 0) <= 1)
    metric_rows = [b for run in items for b in metrics_battles(run)]
    summon_known = [b.get("summonCardPlays") for b in metric_rows if b.get("summonCardPlays") is not None]
    known_cards = [b for b in metric_rows if b.get("cardPlaysKnown") is True]
    return {
        "requestedPolicy": requested,
        "resolvedPolicy": resolved,
        "classId": class_id,
        "scope": scope,
        "maxFloor": max_floor,
        "runs": n,
        "scopeCompleted": completed,
        "victories": victories,
        "defeats": defeats,
        "stopped": stopped,
        "errors": errors,
        "denominator": n,
        "scopeCompletedRate": completed / n if n else None,
        "runClearRate": rate,
        "clearBand": clear_band(rate, applicable),
        "d14": "판정불가",
        "avgNodes": mean([run_body(run).get("nodesCompleted") or 0 for run in items]),
        "avgEndHp": mean([run_body(run).get("hp") or 0 for run in items]),
        "avgVictoryHp": mean([run_body(run).get("hp") or 0 for run in items if status_of(run) == "RunVictory"]),
        "avgGold": mean([run_body(run).get("gold") or 0 for run in items]),
        "avgBattleTurns": mean([b.get("turns") or 0 for b in battles]),
        "battleCount": len(battles),
        "otkBattles": otk,
        "turn30Defeats": turn30,
        "coreTurnLimit": reasons.get("CoreTurnLimit", 0),
        "hpDepleted": reasons.get("HPDepleted", 0),
        "reasons": ";".join(
            "%s=%d" % (name, reasons[name]) for name in sorted(reasons)
        ),
        "sumSacrifices": sum(b.get("sacrifices") or 0 for b in metric_rows),
        "sumFusions": sum(b.get("fusions") or 0 for b in metric_rows),
        "sumAllyDeaths": sum(b.get("allyDeaths") or 0 for b in metric_rows),
        "sumAllySacrificeDeaths": sum(b.get("allySacrificeDeaths") or 0 for b in metric_rows),
        "sumEnemyDeaths": sum(b.get("enemyDeaths") or 0 for b in metric_rows),
        "sumBurnDamage": sum(b.get("burnDamage") or 0 for b in metric_rows),
        "sumPoisonDamage": sum(b.get("poisonDamage") or 0 for b in metric_rows),
        "sumExecuteKills": sum(b.get("executeKills") or 0 for b in metric_rows),
        "queueEmergencies": sum(1 for b in metric_rows if b.get("queueEmergency")),
        "triggerDrops": sum(1 for b in metric_rows if b.get("triggerDropped")),
        "actionLimits": sum(1 for b in metric_rows if b.get("actionLimit")),
        "cardPlaysKnownBattles": len(known_cards),
        "cardPlaysUnknownBattles": sum(1 for b in metric_rows if b.get("cardPlaysKnown") is not True),
        "summonCardPlays": sum(summon_known) if summon_known else None,
        "summonKnownBattles": len(summon_known),
    }


def floor_table(requested, resolved, class_id, scope, max_floor, items):
    rows = []
    n = len(items)
    for floor in range(1, 6):
        reached = sum(1 for run in items if reached_floor(run, floor))
        cleared = sum(1 for run in items if cleared_floor(run, floor))
        rows.append({
            "requestedPolicy": requested,
            "resolvedPolicy": resolved,
            "classId": class_id,
            "scope": scope,
            "maxFloor": max_floor,
            "floor": floor,
            "reached": reached,
            "reachedRate": reached / n if n else None,
            "cleared": cleared,
            "clearedRate": cleared / n if n else None,
            "denominator": n,
        })
    return rows


def node_table(requested, resolved, class_id, items):
    entries = defaultdict(set)
    defeats = defaultdict(set)
    kinds = {}
    for index, run in enumerate(items):
        for battle in run.get("battles") or []:
            node = "F%d-N%d" % (battle.get("floor") or 0, battle.get("node") or 0)
            entries[node].add(index)
            kinds[node] = battle.get("kind") or ""
            if battle.get("outcome") == "Defeat":
                defeats[node].add(index)
    rows = []
    for node in sorted(entries):
        entry_n = len(entries[node])
        defeat_n = len(defeats[node])
        rows.append({
            "requestedPolicy": requested,
            "resolvedPolicy": resolved,
            "classId": class_id,
            "node": node,
            "kind": kinds.get(node, ""),
            "entries": entry_n,
            "defeats": defeat_n,
            "defeatRate": defeat_n / entry_n if entry_n else None,
            "runDenominator": len(items),
        })
    return rows


def kind_table(requested, resolved, class_id, items):
    buckets = defaultdict(list)
    for battle in (b for run in items for b in (run.get("battles") or [])):
        buckets[battle.get("kind") or ""].append(battle)
    rows = []
    for kind in sorted(buckets):
        battles = buckets[kind]
        wins = sum(1 for b in battles if b.get("outcome") == "Victory")
        losses = sum(1 for b in battles if b.get("outcome") == "Defeat")
        other = len(battles) - wins - losses
        decided = wins + losses
        rows.append({
            "requestedPolicy": requested,
            "resolvedPolicy": resolved,
            "classId": class_id,
            "kind": kind,
            "battles": len(battles),
            "victories": wins,
            "defeats": losses,
            "other": other,
            "winRate": wins / decided if decided else None,
            "avgTurns": mean([b.get("turns") or 0 for b in battles]),
            "avgNetHp": mean([b.get("netHp") or 0 for b in battles]),
            "netHpIsNotDamage": "true",
            "d14": "판정불가",
            "otk": sum(1 for b in battles if b.get("outcome") == "Victory" and (b.get("turns") or 0) <= 1),
            "turn30Defeats": sum(1 for b in battles if b.get("outcome") == "Defeat" and (b.get("turns") or 0) >= 30),
        })
    return rows


def card_table(requested, resolved, class_id, items):
    played = defaultdict(int)
    failed = defaultdict(int)
    known = 0
    unknown = 0
    for battle in (b for run in items for b in metrics_battles(run)):
        if battle.get("cardPlaysKnown") is True:
            known += 1
            for card, count in (battle.get("played") or {}).items():
                played[card] += count
            for card, count in (battle.get("failed") or {}).items():
                failed[card] += count
        else:
            unknown += 1
    total_played = sum(played.values())
    rows = []
    for card in sorted(set(played) | set(failed)):
        rows.append({
            "requestedPolicy": requested,
            "resolvedPolicy": resolved,
            "classId": class_id,
            "cardId": card,
            "played": played[card],
            "failed": failed[card],
            "playShare": (played[card] / total_played) if total_played else None,
            "knownBattles": known,
            "unknownBattles": unknown,
        })
    return rows


def relic_table(requested, resolved, class_id, items):
    known = []
    for run in items:
        relics = owned_relics(run)
        if relics is None:
            continue
        known.append((run, set(relics)))
    if not known:
        return []
    ids = sorted(set().union(*(owned for _, owned in known)))
    rows = []
    known_n = len(known)
    for relic in ids:
        holders = [(run, owned) for run, owned in known if relic in owned]
        holder_wins = sum(1 for run, _ in holders if status_of(run) == "RunVictory")
        others = [(run, owned) for run, owned in known if relic not in owned]
        other_wins = sum(1 for run, _ in others if status_of(run) == "RunVictory")
        rows.append({
            "requestedPolicy": requested,
            "resolvedPolicy": resolved,
            "classId": class_id,
            "relicId": relic,
            "knownRuns": known_n,
            "holders": len(holders),
            "holderVictories": holder_wins,
            "holderClearRate": holder_wins / len(holders) if holders else None,
            "nonHolders": len(others),
            "nonHolderVictories": other_wins,
            "nonHolderClearRate": other_wins / len(others) if others else None,
            "relation": "correlation",
        })
    return rows


def write_csv(path, rows, fields):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields, extrasaction="ignore")
        writer.writeheader()
        for row in rows:
            writer.writerow({name: num(row.get(name)) for name in fields})


CLASS_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "scope", "maxFloor",
    "runs", "scopeCompleted", "victories", "defeats", "stopped", "errors", "denominator",
    "scopeCompletedRate", "runClearRate", "clearBand", "d14",
    "avgNodes", "avgEndHp", "avgVictoryHp", "avgGold", "avgBattleTurns", "battleCount",
    "otkBattles", "turn30Defeats", "coreTurnLimit", "hpDepleted", "reasons",
    "sumSacrifices", "sumFusions", "sumAllyDeaths", "sumAllySacrificeDeaths",
    "sumEnemyDeaths", "sumBurnDamage", "sumPoisonDamage", "sumExecuteKills",
    "queueEmergencies", "triggerDrops", "actionLimits",
    "cardPlaysKnownBattles", "cardPlaysUnknownBattles", "summonCardPlays", "summonKnownBattles",
)
FLOOR_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "scope", "maxFloor", "floor",
    "reached", "reachedRate", "cleared", "clearedRate", "denominator",
)
NODE_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "node", "kind",
    "entries", "defeats", "defeatRate", "runDenominator",
)
KIND_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "kind",
    "battles", "victories", "defeats", "other", "winRate", "avgTurns", "avgNetHp",
    "netHpIsNotDamage", "d14", "otk", "turn30Defeats",
)
CARD_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "cardId",
    "played", "failed", "playShare", "knownBattles", "unknownBattles",
)
RELIC_FIELDS = (
    "requestedPolicy", "resolvedPolicy", "classId", "relicId",
    "knownRuns", "holders", "holderVictories", "holderClearRate",
    "nonHolders", "nonHolderVictories", "nonHolderClearRate", "relation",
)


def write_tables(result, out_dir):
    out = Path(out_dir)
    write_csv(out / "class_policy.csv", result["classPolicy"], CLASS_FIELDS)
    write_csv(out / "floor_reach.csv", result["floors"], FLOOR_FIELDS)
    write_csv(out / "node_defeat.csv", result["nodes"], NODE_FIELDS)
    write_csv(out / "battle_kind.csv", result["kinds"], KIND_FIELDS)
    write_csv(out / "cards.csv", result["cards"], CARD_FIELDS)
    write_csv(out / "relics.csv", result["relics"], RELIC_FIELDS)
    (out / "summary.json").write_text(
        json.dumps(
            {
                "runs": result["runs"],
                "d14": result["d14"],
                "uncollected": result["uncollected"],
                "classPolicy": result["classPolicy"],
            },
            ensure_ascii=False,
            indent=2,
        ),
        encoding="utf-8",
    )


def compare_simulator_csv(runs, csv_path):
    """시뮬레이터 클래스 CSV와 승·패·중단·오류 수가 같은지 본다."""
    by_class = defaultdict(list)
    for run in runs:
        by_class[run.get("classId") or ""].append(run)
    mismatches = []
    with Path(csv_path).open(encoding="utf-8", newline="") as handle:
        for row in csv.DictReader(handle):
            items = by_class.get(row["classId"], [])
            expected = {
                "runs": len(items),
                "completed": sum(1 for run in items if status_of(run) == "ScopeCompleted"),
                "victories": sum(1 for run in items if status_of(run) == "RunVictory"),
                "defeats": sum(1 for run in items if status_of(run) == "Defeat"),
                "stopped": sum(1 for run in items if status_of(run) == "Stopped"),
                "errors": sum(1 for run in items if is_error(run)),
            }
            for name, value in expected.items():
                if int(row[name] or 0) != value:
                    mismatches.append("%s %s csv=%s agg=%s" % (row["classId"], name, row[name], value))
    return mismatches


def main(argv):
    if len(argv) < 3 or argv[1] != "--out":
        print("사용법: python tools/analyze_balance.py --out <폴더> <json>...", file=sys.stderr)
        return 2
    out = argv[2]
    paths = argv[3:]
    if not paths:
        print("JSON 파일이 없습니다.", file=sys.stderr)
        return 2
    runs = load_documents(paths)
    result = aggregate(runs)
    write_tables(result, out)
    print("runs=%d d14=%s" % (result["runs"], result["d14"]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
