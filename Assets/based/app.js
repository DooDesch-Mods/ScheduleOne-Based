const $ = id => document.getElementById(id);
const PHOTO_GAP = 90, SETTLE = 260;
let current = null;
let drawn = '';
let listed = '';
let pictured = '';
let opened = false;
// The state each build was last drawn in, so a change plays once and a repaint of the same state stays still.
const shownState = {};

function div(className, text) {
  const node = document.createElement('div');
  node.className = className;
  if (text) node.textContent = text;
  return node;
}

function image(className, src) {
  const node = document.createElement('img');
  node.className = className;
  node.src = src;
  return node;
}

function place(node, box) {
  node.style.left = box.left + 'px';
  node.style.top = box.top + 'px';
  node.style.width = box.width + 'px';
  node.style.height = box.height + 'px';
  return node;
}

function show(id, visible) {
  $(id).style.display = visible ? 'flex' : 'none';
}

function sound(name) {
  const answer = s1.call('plan.sound', name);
  if (answer !== 'ok') console.error('The board sound ' + name + ' returned ' + answer + '.');
}

function drawSteps(steps) {
  const host = $('steps');
  host.replaceChildren();
  for (const step of steps) {
    const node = div('step ' + step.state);
    node.appendChild(div('box', step.state === 'done' ? 'X' : ''));
    node.appendChild(div('step-label', step.label));
    host.appendChild(node);
  }
}

function drawPlan(plan) {
  const key = JSON.stringify(plan);
  if (key === drawn) return;
  drawn = key;
  const host = $('drawing');
  host.replaceChildren();
  host.style.width = plan.width + 'px';
  host.style.height = plan.height + 'px';
  for (const fill of plan.fills) host.appendChild(place(div('fill ' + fill.kind), fill));
  for (const wall of plan.walls) host.appendChild(place(div('wall'), wall));
  for (const cut of plan.cuts) host.appendChild(place(div('cut'), cut));
  for (const label of plan.labels) {
    const node = place(div(label.width < 80 ? 'label tight' : 'label'), label);
    node.appendChild(div('area', label.area));
    node.appendChild(div('name', label.name));
    host.appendChild(node);
  }
}

function select(id) {
  const answer = s1.call('plan.select', id);
  if (answer !== 'ok') console.error('Selecting the build ' + id + ' returned ' + answer + '.');
  sound('page');
  render(s1.call('plan.state'));
}

const isGrey = state => state === 'locked';

// The photo with what lies on it: the grey print of a locked build, the strip of a build under construction, the
// stamp of a finished one. "delay" is when a change since the last look plays, or -1 on the wall, where nothing moves.
// A picture of another mod's build comes from the mod and not from this folder, so it has no file name.
const photoFile = (name, look) => name + look + (name.startsWith('s1://') ? '' : '.jpg');

function photo(build, delay) {
  const node = div('photo');
  node.appendChild(image('print', photoFile(build.photo, '')));
  const before = delay < 0 ? build.state : shownState[build.id] || build.seen;
  const changed = before !== build.state;
  shownState[build.id] = build.state;

  if (build.state !== 'mystery' && (isGrey(build.state) || isGrey(before))) {
    const grey = image('print grey', photoFile(build.photo, '-grey'));
    node.appendChild(grey);
    if (!isGrey(build.state)) setTimeout(() => { grey.className = 'print grey gone'; sound('colour'); }, delay);
  }
  if (build.strip) {
    const strip = div('strip');
    strip.appendChild(div('strip-text', build.strip));
    const bars = div('bars');
    for (let i = 0; i < build.nightsTotal; i++) bars.appendChild(div(i < build.nightsDone ? 'bar done' : 'bar'));
    strip.appendChild(bars);
    node.appendChild(strip);
    if (changed) {
      strip.className = 'strip off';
      setTimeout(() => { strip.className = 'strip'; sound('tape'); }, delay);
    }
  }
  if (build.stamp) {
    const holder = div('stamp-holder');
    const stamp = div('stamp', build.stamp);
    holder.appendChild(stamp);
    node.appendChild(holder);
    if (changed) {
      stamp.className = 'stamp off';
      setTimeout(() => { stamp.className = 'stamp'; sound('stamp'); }, delay);
    }
  }
  return node;
}

function drawBuilds(builds, wall) {
  const key = JSON.stringify(builds);
  if (key === listed) return;
  listed = key;
  const host = $('builds');
  host.replaceChildren();
  host.className = 'builds n' + Math.max(3, Math.min(6, builds.length));
  const dealing = !wall && !opened;
  const settled = dealing ? builds.length * PHOTO_GAP + SETTLE : SETTLE;
  let changes = 0;
  builds.forEach((build, index) => {
    const node = document.createElement('button');
    const className = 'build ' + build.state + ' tilt' + index % 4;
    const before = shownState[build.id] || build.seen;
    const delay = wall ? -1 : settled + (before !== build.state ? changes++ : 0) * SETTLE;
    node.className = dealing ? className + ' off' : className;
    node.appendChild(photo(build, delay));
    node.appendChild(div('build-head', build.name));
    if (build.price) node.appendChild(div('build-price', build.price));
    const info = [build.nights, build.staff].filter(t => t).join(', ');
    if (info) node.appendChild(div('build-info', info));
    if (build.status) node.appendChild(div('build-status', build.status));
    node.appendChild(image('pin', 'tape.png'));
    if (!wall && build.state !== 'mystery') node.addEventListener('click', () => select(build.id));
    host.appendChild(node);
    if (dealing) setTimeout(() => { node.className = className; sound('photo'); }, 40 + index * PHOTO_GAP);
  });
  if (!wall) opened = true;
}

function renderList(data) {
  drawBuilds(data.builds, data.wall);
  $('count').textContent = data.count;
  $('hint').textContent = data.hint;
  $('list-notice').textContent = data.notice;
  $('list-payment').textContent = data.payment;
  $('list-take').textContent = data.take;
  $('permit').textContent = data.permit;
  $('permit').disabled = !data.canBuyPermit;
  show('hint', data.hint.length > 0 && data.notice.length === 0 && data.payment.length === 0);
  show('list-notice', data.notice.length > 0);
  show('list-payment', data.payment.length > 0);
  show('list-take', data.take.length > 0);
  show('permit', data.permit.length > 0);
}

function drawPhoto(card) {
  const key = JSON.stringify(card);
  if (key === pictured) return;
  pictured = key;
  const host = $('photo');
  host.replaceChildren();
  host.appendChild(photo(card, SETTLE));
}

function render(raw) {
  if (raw === null || raw === undefined) { console.error('The construction plan returned no state.'); return; }
  try {
    const data = JSON.parse(raw);
    current = data;
    const list = data.mode === 'menu';
    $('shade').className = data.wall ? 'shade wall' : 'shade';
    $('title').textContent = data.title;
    show('list', list);
    show('count', list);
    show('content', !list);
    if (list) { renderList(data); return; }
    // The list draws anew when the player comes back to it.
    listed = '';
    drawPhoto(data.card);
    drawPlan(data.drawing);
    $('back').textContent = '< ' + data.back;
    show('steps', data.steps.length > 0);
    $('status').textContent = data.status;
    $('progress').textContent = data.progress;
    $('rights-label').textContent = data.rightsLabel;
    $('rights').textContent = data.rights;
    $('construction-label').textContent = data.constructionLabel;
    $('construction').textContent = data.construction;
    $('rights-row').className = data.rightsPaid ? 'cost paid' : 'cost';
    $('rights-row').style.display = data.rightsShown ? 'flex' : 'none';
    $('construction-row').className = data.constructionPaid ? 'cost paid' : 'cost';
    $('duration').textContent = data.duration;
    $('cash').textContent = data.cash;
    $('notice').textContent = data.notice;
    $('payment').textContent = data.payment;
    $('buy').textContent = data.buy;
    $('buy').disabled = !data.canBuy;
    $('take').textContent = data.take;
    show('buy', data.canOrder);
    show('take', data.take.length > 0);
    $('undo').textContent = data.undo;
    show('undo', data.undo.length > 0);
    $('movers').textContent = data.movers;
    show('movers', data.movers.length > 0);
    show('report', !data.ordering);
    // Once the bills are paid, the page gives their room to the progress, which also counts the nights.
    show('costs', data.ordering);
    show('notice', data.notice.length > 0);
    show('payment', data.payment.length > 0);
    const notes = $('notes');
    notes.replaceChildren();
    for (const line of data.notes) notes.appendChild(div('note', line));
    drawSteps(data.steps);
  } catch (error) { console.error('Construction plan render failed: ' + error.message); }
}

function take() {
  if (s1.call('plan.take') === null) console.error('Taking the project folder returned no answer.');
  render(s1.call('plan.state'));
}

$('buy').addEventListener('click', () => {
  if (!current || !current.canBuy) return;
  const answer = s1.call('plan.buy', current.buyKind);
  if (answer === null || answer === undefined) console.error('The purchase request returned no acknowledgement.');
  render(s1.call('plan.state'));
});
$('permit').addEventListener('click', () => {
  if (!current || !current.canBuyPermit) return;
  const answer = s1.call('plan.buy', 'rights');
  if (answer === null || answer === undefined) console.error('The permit request returned no acknowledgement.');
  render(s1.call('plan.state'));
});
$('movers').addEventListener('click', () => {
  if (!current || !current.movers) return;
  const answer = s1.call('plan.buy', 'movers');
  if (answer === null || answer === undefined) console.error('The order with the crew move returned no acknowledgement.');
  render(s1.call('plan.state'));
});
$('undo').addEventListener('click', () => {
  if (!current || !current.undo) return;
  const answer = s1.call('plan.undo');
  if (answer === null || answer === undefined) console.error('The undo request returned no answer.');
  render(s1.call('plan.state'));
});
$('take').addEventListener('click', take);
$('list-take').addEventListener('click', take);
$('back').addEventListener('click', () => select(''));
$('close').addEventListener('click', () => s1.call('plan.close'));
s1.on('plan.changed', render);
render(s1.call('plan.state'));
