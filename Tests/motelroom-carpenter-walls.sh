set -u
# Carpenter arrival in backroom-walls after a same-day jump from backroom-posts: position every 15 s for 105 s, then PASS
# when he stands within 1 m (horizontal) of a walls anchor and no "did not arrive" line was written.
cd "$(dirname "$0")/../.." && TMPD=$(mktemp -d) && TMPW=$(cygpath -m "$TMPD" 2>/dev/null || echo "$TMPD")
S="python Workspace/tools/bridge/s1.py --slot ${SLOT:-mptest}"
LOG="${SLOTDIR:-_MPTest}/Schedule I/MelonLoader/Latest.log"
$S time 1100 > /dev/null 2>&1
phase() {
  local off; off=$(stat -c %s "$LOG")
  $S run "baseddiag site=motelroom phase $1" > /dev/null 2>&1
  for i in $(seq 1 60); do tail -c +$((off+1)) "$LOG" | grep -q "construction moved to" && break; sleep 0.5; done
  if ! tail -c +$((off+1)) "$LOG" | grep -q "construction moved to"; then echo "FAIL phase $1"; exit 2; fi
  tail -c +$((off+1)) "$LOG" | grep "construction moved to" | cut -c1-160
}
where() {
  local off; off=$(stat -c %s "$LOG")
  $S run "baseddiag site=motelroom workers" > /dev/null 2>&1
  sleep 1
  tail -c +$((off+1)) "$LOG" | grep "worker diagnostics" | grep "based_motel_carpenter" | tail -n 1 > $TMPD/carp-diag.txt
  python -c "
import json,math,sys
t=open(r'$TMPW/carp-diag.txt').read()
i=t.find('{')
if i<0: print('$1 FAIL no carpenter diagnostics'); sys.exit()
d=json.loads(t[i:])
p=d.get('position') or d.get('pos')
if isinstance(p,dict): p=[p['x'],p['y'],p['z']]
a=d.get('anchor')
best=math.hypot(p[0]-a[0],p[2]-a[2]) if a else 99.0
print('$1', 'phase', d.get('phase'), 'pos', [round(v,2) for v in p], 'anchor', a and [round(v,2) for v in a], 'dist %.2f m' % best, 'atAnchor', d.get('atAnchor'), 'walking', d.get('walking'), 'hammering', d.get('hammering'))
open(r'$TMPW/carp-best.txt','w').write('%.2f' % best)
"
}
phase backroom:backroom-posts
sleep 20
where posts-20s
START=$(stat -c %s "$LOG")
phase backroom:backroom-walls
for t in 15 30 45 60 75 90 105; do sleep 14; where walls-${t}s; done
fails=$(tail -c +$((START+1)) "$LOG" | grep -c "did not arrive")
best=$(cat $TMPD/carp-best.txt)
tail -c +$((START+1)) "$LOG" | grep "did not arrive" | cut -c1-300
if [ "$fails" = "0" ] && python -c "import sys; sys.exit(0 if float('$best') <= 1.0 else 1)"; then echo "PASS carpenter-arrives-walls ($best m, 0 timeouts)"; else echo "FAIL carpenter-arrives-walls ($best m, $fails timeouts)"; fi
echo "ARRIVE DONE"
