'use strict';

// Пороги храним в единицах формы. В RAS время передаётся в мс, объём в байтах.
const monitorFields = {
  call: ['Вызов, с', 30, 120, 1000],
  db: ['Время в СУБД, с', 15, 45, 1000],
  cpu: ['ЦП, с', 30, 90, 1000],
  ram: ['Память, МиБ', 1024, 3072, 1048576],
  read: ['Чтение, МиБ', 1024, 4096, 1048576]
};
function monitorLimits(profile, saved = {}) {
  const limits = {};
  for (const [key, [,warn,crit,unit]] of Object.entries(monitorFields)) {
    const pair = saved?.[profile]?.[key];
    const valid = Array.isArray(pair) && pair.length === 2 &&
      pair.every(v => Number.isInteger(v) && v > 0 && v <= 10000000) && pair[0] < pair[1];
    limits[key] = (valid ? pair : [warn,crit]).map(v => v * unit);
  }
  return limits;
}

const monitorMetrics = {
  cpu: ['ЦП, с', 'cpuTimeLast5Min', 1000],
  db: ['СУБД, с', 'durationLast5MinDbms', 1000],
  calls: ['Вызовы', 'callsLast5Min', 1],
  read: ['Чтение, МиБ', 'readLast5Min', 1048576],
  write: ['Запись, МиБ', 'writeLast5Min', 1048576]
};
function monitorAdd(total, session) {
  for (const [key, [,field,unit]] of Object.entries(monitorMetrics))
    total[key] = (total[key] || 0) + (session[field] || 0) / unit;
  total.count = (total.count || 0) + 1;
  if (session.blockedByLs > 0 || session.blockedByDbms > 0) total.waiting++;
  return total;
}
function monitorRank(samples, by, metric) {
  const groups = new Map();
  for (const sample of samples) {
    for (const session of sample.sessions) {
      const user = session.userName || ('Без имени · ' + (session.appId || '—'));
      const id = JSON.stringify([sample.key, session.infobaseId, by === 'user' ? user : null]);
      if (!groups.has(id)) groups.set(id, { sample, user, base: session.infobaseId, waiting: 0 });
      const group = monitorAdd(groups.get(id), session);
      const field = monitorMetrics[metric][1];
      if (!group.top || (session[field] || 0) > (group.top[field] || 0)) group.top = session;
    }
  }
  return [...groups.values()].sort((a,b) => b[metric] - a[metric] || b.count - a.count);
}

// RAS указывает номера сеансов внутри кластера. Ветви двух типов обходятся отдельно.
function* monitorChains(sample) {
  const index = new Map();
  for (const s of sample.sessions) index.set(s.number, index.has(s.number) ? null : s);
  const links = s => [['СУБД', s.blockedByDbms], ['1С', s.blockedByLs]].filter(([,n]) => n > 0);
  for (const start of sample.sessions) {
    if (!links(start).length) continue;
    const queue = [{path: [start], labels: []}];
    let steps = 0;
    while (queue.length) {
      const {path,labels} = queue.pop(), tail = path.at(-1);
      const edges = links(tail);
      if (++steps > 128 || path.length > 64) {
        yield {path,labels,status:'Предел обхода'};
        break;
      }
      if (!edges.length) yield {path,labels,status:sample.complete ? 'Источник' : 'Видимый источник'};
      for (const [label,number] of edges) {
        const next = index.get(number);
        const branch = {path:[...path,next || {number}],labels:[...labels,label]};
        if (!next) yield {...branch,status:'Нет данных о сеансе'};
        else if (path.includes(next)) yield {...branch,status:'Цикл ожидания'};
        else queue.push(branch);
      }
    }
  }
}
function monitorProfile(node) {
  const tone = node && envTone(envOf(node));
  return tone === 'dev' ? 'DEV' : tone === 'prod' ? 'PROD' : 'Другие';
}
function configureMonitor(refresh) {
  const form = el('form', {class:'monitor-settings'});
  const data = storage.get('monitor-limits', {});
  const fields = {};
  const profiles = ['PROD','DEV','Другие'];
  const nav = el('div',{class:'mon-nav',role:'group','aria-label':'Среда'});
  const groups = new Map();
  function selectProfile(profile) {
    for (const [name,group] of groups) group.hidden = name !== profile;
    for (const button of nav.children) button.setAttribute('aria-pressed',String(button.textContent===profile));
  }
  form.append(nav);
  for (const profile of profiles) {
    nav.append(el('button',{type:'button',onclick:()=>selectProfile(profile)},profile));
    const limits = monitorLimits(profile,data);
    const group = el('fieldset',{},el('legend',{},profile),el('span',{},'Показатель'),
      el('span',{},'Внимание'),el('span',{},'Критично'));
    fields[profile] = {};
    for (const [key,[label,w,c,unit]] of Object.entries(monitorFields)) {
      group.append(el('strong',{},label));
      fields[profile][key] = limits[key].map((n,i) => {
        const input = el('input',{type:'number',min:1,max:10000000,required:true,value:n/unit,
          'aria-label':[profile,label,i?'Критично':'Внимание'].join(' · '),
          oninput:() => input.setCustomValidity('')});
        input.defaultValue = i ? c : w;
        group.append(input);
        return input;
      });
    }
    groups.set(profile,group);
    form.append(group);
  }
  selectProfile('PROD');
  form.prepend(el('p',{},'Личные настройки в этом браузере. Для ЦП, памяти и чтения берётся большее из значений за текущий вызов и последние 5 минут.'));
  form.append(el('button',{type:'button',class:'btn',onclick:()=>{
    for (const input of form.querySelector('fieldset:not([hidden])').querySelectorAll('input')) {
      input.value = input.defaultValue;
      input.setCustomValidity('');
    }
  }},'Сбросить пороги этой среды'));
  openModal({title:'Пороги мониторинга',body:form,buttons:[{text:'Отмена'},
    {text:'Сохранить',cls:'btn-accent',onClick:()=>{
      const next = {};
      for (const [profile,group] of Object.entries(fields)) {
        next[profile] = {};
        for (const [key,[w,c]] of Object.entries(group)) {
          c.setCustomValidity(+c.value <= +w.value ? 'Критический порог должен быть выше предупреждения' : '');
          next[profile][key] = [+w.value,+c.value];
        }
      }
      for (const [name,group] of groups) {
        if (!group.querySelector('input:invalid')) continue;
        selectProfile(name);
        form.reportValidity();
        return false;
      }
      storage.set('monitor-limits',next);
      if (JSON.stringify(storage.get('monitor-limits')) !== JSON.stringify(next)) {
        toast('Не удалось сохранить пороги в браузере','warn'); return false;
      }
      refresh();
    }}]});
}

const monitorHistory = new Map();
const monitorNumber = n => n == null ? '—' : n.toLocaleString('ru-RU',{maximumFractionDigits:2});
const monitorTime = t => new Date(t).toLocaleTimeString('ru-RU');
function monitorCapture(samples) {
  const now = Date.now();
  for (const key of monitorHistory.keys()) if (!samples.has(key)) monitorHistory.delete(key);
  for (const [key,sample] of samples) {
    const points = monitorHistory.get(key) || [];
    const total = {time:now,waiting:0,count:0,ms:sample.ms,complete:sample.complete};
    for (const k of Object.keys(monitorMetrics)) total[k] = 0;
    for (const s of sample.sessions) monitorAdd(total,s);
    points.push(total);
    if (points.length > 120) points.shift();
    monitorHistory.set(key,points);
  }
}

function monitorPlot(sample,metric) {
  const points = monitorHistory.get(sample.key) || [];
  const value = p => p?.complete ? p[metric] : null;
  const peak = points.some(p=>p.complete) ? Math.max(0,...points.map(value)) : null;
  const latest = points.at(-1);
  const title = monitorMetrics[metric][0];
  const plot = el('div',{class:'mon-plot',role:'img','aria-label':title+' по опросам, пик '+monitorNumber(peak)});
  for (const p of points) {
    const height = 100 * value(p) / (peak || 1);
    plot.append(el('span',{class:p.complete?'':'gap',title:monitorTime(p.time)+' · '+monitorNumber(value(p)),
      style:'--level:'+height+'%'}));
  }
  const detail = el('details',{dataset:{key:sample.key}},el('summary',{},'Замеры ('+points.length+')'));
  detail.addEventListener('toggle',()=>{
    if (!detail.open || detail.children.length>1) return;
    for (const p of [...points].reverse()) detail.append(el('div',{class:'mon-line'},
      monitorTime(p.time), el('span',{},p.complete ? title+' · '+monitorNumber(value(p)) : 'Неполный опрос'),
      el('span',{},p.ms+' мс')));
  });
  return el('article',{class:'mon-chart'},
    el('div',{class:'mon-line'},el('strong',{},sample.name),envBadge(sample.env),el('b',{},title+' · '+monitorNumber(value(latest)))),
    el('div',{class:'mon-line muted'},'Сеансов '+sample.sessions.length+' · Ожидают '+latest.waiting,
      el('span',{},'Опрос '+sample.ms+' мс')),
    plot, el('div',{class:'mon-line muted'},monitorTime(points[0].time),
      el('span',{},'Пик '+monitorNumber(peak)),monitorTime(latest.time)),detail);
}

function createMonitor(grid,empty) {
  let tab = 'issues', metric = 'cpu', by = 'user', limit = 30;
  let samples = new Map(), loaded = false;
  const view = el('div',{class:'mon-view',hidden:true});
  const picker = (label,options,change) => el('select',{'aria-label':label,onchange:e=>{change(e.target.value); limit=30; paint();}},
    options.map(([value,text])=>el('option',{value},text)));
  const cluster = picker('Кластер',[['','Все кластеры']],()=>{});
  const measures = picker('Показатель',Object.entries(monitorMetrics).map(([k,[v]])=>[k,v]),v=>metric=v);
  const group = picker('Группировка',[['user','По пользователям'],['base','По базам']],v=>by=v);
  const nav = el('div',{class:'mon-nav',role:'group','aria-label':'Разделы мониторинга'});
  for (const [id,label] of [['issues','Проблемы'],['load','Нагрузка'],['locks','Блокировки'],['rank','Рейтинг']])
    nav.append(el('button',{type:'button','aria-pressed':String(id===tab),dataset:{tab:id},onclick:()=>{
      tab=id; limit=30; paint(); view.scrollTop=0;
    }},label));
  const controls = el('div',{class:'mon-tools'},nav,cluster,group,measures);
  const settings = el('button',{class:'btn',onclick:()=>configureMonitor(()=>runRefresh())},icon('settings'),'Пороги');
  const sessionButton = (sample,s) => {
    const text = '№ '+s.number+(s.userName?' · '+s.userName:'');
    if (!s.id) return el('span',{},text);
    return el('button',{class:'table-nav-link',onclick:()=>showSessionDiagnosticsModal({
      ...(sample.issues.get(s.id) || s),lookup:sample.lookup,serverKey:sample.serverKey,clusterId:sample.clusterId
    },grid)},text);
  };
  function visibility(hasRows) {
    grid.element.hidden = tab!=='issues' || !hasRows;
    empty.hidden = tab!=='issues' || hasRows;
  }
  function paint() {
    for (const btn of nav.children) btn.setAttribute('aria-pressed',String(btn.dataset.tab===tab));
    group.hidden = tab!=='rank';
    measures.hidden = tab!=='rank' && tab!=='load';
    cluster.hidden = view.hidden = tab==='issues';
    visibility(grid.rows?.length>0);
    if (view.hidden) return;
    const active = [...samples.values()].filter(s=>!cluster.value || s.key===cluster.value);
    const body = document.createDocumentFragment();
    const note = text=>body.append(el('p',{class:'mon-note'},text));
    if (!loaded) note('Ожидаем результаты первого опроса…');
    else if (!active.length) note('Нет результатов опроса. Проверьте подключения к кластерам.');
    else {
      if (active.some(s=>!s.complete)) note('Опрос неполный. Показаны доступные сеансы, пропуски на графике отмечены штриховкой.');
      if (tab==='load') {
        note('Каждый столбец — сумма за последние 5 минут на момент опроса. Вкладка хранит до 120 замеров. Нажмите «Обновить» для нового замера.');
        body.append(el('div',{class:'mon-charts'},active.map(s=>monitorPlot(s,metric))));
      } else if (tab==='rank') {
        note('Сумма за последние 5 минут в пределах одной базы. Номер открывает сеанс с наибольшим вкладом в выбранный показатель.');
        const rows = monitorRank(active,by,metric);
        if (!rows.length) note('Нет сеансов для сравнения.');
        rows.slice(0,limit).forEach((r,i)=>{
          const base = r.sample.lookup.infobaseName(r.base) || r.base || 'Без базы';
          body.append(el('div',{class:'mon-rank'},el('span',{class:'muted'},i+1),
            el('div',{},el('strong',{},by==='user'?r.user:base),
              el('div',{class:'muted'},r.sample.name+(by==='user'?' · '+base:'' )+' · Сеансов '+r.count)),
            el('div',{},el('b',{},monitorNumber(r[metric])+' · '+monitorMetrics[metric][0]),
              el('progress',{value:r[metric],max:rows[0][metric]||1,'aria-label':'Относительно лидера'})),
            sessionButton(r.sample,r.top)));
        });
        more(rows.length);
      } else {
        note('Слева — ожидающий сеанс, справа — кто его удерживает. Стрелка показывает тип блокировки. Нажмите номер для диагностики.');
        let count = 0;
        chains: for (const s of active) for (const chain of monitorChains(s)) {
          if (++count>limit) break chains;
          const root = chain.path.at(-1);
          const base = s.lookup.infobaseName(chain.path[0].infobaseId) || chain.path[0].infobaseId;
          body.append(el('article',{class:'mon-chain'},
            el('div',{class:'mon-line'},el('span',{class:'muted'},[s.name,base].filter(Boolean).join(' · ')),
              el('strong',{},chain.status+(chain.status.includes('источник')||chain.status==='Источник'?' № '+root.number:''))),
            el('div',{class:'mon-path'},chain.path.flatMap((item,i)=>[
              i ? el('span',{class:'muted'},chain.labels[i-1]+' →') : null,sessionButton(s,item)]))));
        }
        if (!count) note('В полученных сеансах нет ожиданий блокировок.');
        more(count, true);
      }
    }
    function more(count, truncated=false) {
      if (count>limit) body.append(el('button',{class:'btn',onclick:()=>{limit+=30;paint();}},truncated?'Показать ещё':'Показать ещё · осталось '+(count-limit)));
    }
    const expanded = new Set([...view.querySelectorAll('details[open]')].map(d=>d.dataset.key));
    for (const detail of body.querySelectorAll('details')) detail.open = expanded.has(detail.dataset.key);
    view.replaceChildren(body);
  }
  function update(next) {
    if (!view.isConnected) return;
    loaded = true;
    samples = next;
    monitorCapture(samples);
    const prev = cluster.value;
    cluster.replaceChildren(el('option',{value:''},'Все кластеры'),...[...samples.values()].map(s=>
      el('option',{value:s.key,selected:s.key===prev},[s.env,s.name].filter(Boolean).join(' · '))));
    paint();
  }
  paint();
  function refreshNames() {
    if (tab==='rank' || tab==='locks') paint();
  }
  return {controls,view,settings,visibility,update,refreshNames};
}
