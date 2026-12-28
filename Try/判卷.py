# 用法：python3 Try/判卷.py Try/考题.json 答卷.json
import json, sys
paper = {x['no']: x for x in json.load(open(sys.argv[1]))}
wrong = 0
sheet = json.load(open(sys.argv[2]))
def fits(want, got, key):
    if key in ('has',): return want in got.get('title', '')
    if key == 'location': return want in (got.get('location') or '')
    v = got.get(key)
    # 说得通的名字有好几个。
    if key == 'calendar': return v in want if isinstance(want, list) else v == want
    if key == 'remind_before':
        tidy = lambda x: sorted(set(x if isinstance(x, list) else [x] if x is not None else []), reverse=True)
        return tidy(want) == tidy(v)
    if key == 'days': return sorted(want) == sorted(v or [])
    if key == 'start' and got.get('all_day'): return (v or '')[:10] == want[:10]
    if key == 'end' and got.get('all_day', want and len(want) == 10): return (v or '')[:10] == want[:10]
    return v == want
# 没说的不许自己加。
EXTRA = {'end': None, 'all_day': False, 'every': 1, 'days': [], 'until': None, 'times': None, 'remind_before': [], 'repeat': 'none'}
def same(want, got):
    # 每周那天跟开始那天是同一天，写不写都一样。
    if len(got.get('days') or []) == 1 and got.get('start'):
        import datetime
        if datetime.date.fromisoformat(got['start'][:10]).strftime('%a').lower() == got['days'][0]: got = {k: v for k, v in got.items() if k != 'days'}
    bad = [k for k in want if k not in ('tool', 'events') and not fits(want[k], got, k)]
    for k, blank in EXTRA.items():
        if k not in want and got.get(k) not in (None, blank, 0, [0], ''): bad.append(f'多填了{k}')
    return bad
for row in sheet:
    item = paper[row['no']]
    calls = [(c['function']['name'], json.loads(c['function']['arguments'] or '{}')) for c in row['calls']]
    why = []
    left = list(calls)
    for want in item['expect']:
        hit = [c for c in left if c[0] == want['tool']]
        if want['tool'] == 'add_events':
            got = [e for c in hit for e in c[1].get('events', [])]
            if len(got) != len(want['events']): why.append(f"要 {len(want['events'])} 件，记了 {len(got)} 件")
            for w, g in zip(sorted(want['events'], key=lambda e: e.get('start', '')), sorted(got, key=lambda e: e.get('start', ''))): why += same(w, g)
            left = [c for c in left if c[0] != 'add_events']
        elif not hit: why.append(f"没有 {want['tool']}")
        else:
            left.remove(hit[0]); why += same(want, hit[0][1]) if want['tool'] == 'update_event' else [k for k in want if k != 'tool' and hit[0][1].get(k) != want[k]]
    why += [f'多了 {c[0]}' for c in left]
    if why:
        wrong += 1
        print(f"错 {row['no']} [{item['kind']}]「{item['say']}」{why}\n     {json.dumps(calls, ensure_ascii=False)[:400]}")
print(f"对 {len(sheet) - wrong} / {len(sheet)}，最慢 {max(r['seconds'] for r in sheet):.1f} 秒")
