const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const src = fs.readFileSync(path.join(__dirname, '../src/OneSClusterConsole.Web/wwwroot/js/monitor.js'), 'utf8');
const {monitorLimits,monitorRank,monitorChains,monitorHistory,monitorCapture} =
  require('node:vm').runInNewContext(src + '\n;({monitorLimits,monitorRank,monitorChains,monitorHistory,monitorCapture})');

test('Профили независимы, неверный диапазон заменяется стандартным', () => {
  const saved = {DEV:{cpu:[1,3],read:[2,1]}};
  assert.equal(monitorLimits('DEV',saved).cpu[1],3000);
  assert.equal(monitorLimits('PROD',saved).cpu[1],90000);
  assert.equal(monitorLimits('DEV',saved).read[0],1048576*1024);
});

test('Смешанная цепочка и потерянный источник', () => {
  const sessions = [{number:1,blockedByLs:2},{number:2,blockedByDbms:3},{number:3}];
  const chain = monitorChains({sessions,complete:true}).next().value;
  assert.equal(chain.path.at(-1).number,3);
  assert.equal(chain.labels.join(','),'1С,СУБД');
  assert.equal(chain.status,'Источник');
  assert.equal(monitorChains({sessions,complete:false}).next().value.status,'Видимый источник');
  sessions.pop();
  assert.equal(monitorChains({sessions}).next().value.status,'Нет данных о сеансе');
  sessions[1].blockedByDbms=1;
  assert.equal(monitorChains({sessions}).next().value.status,'Цикл ожидания');
});

test('Рейтинг разделяет базы и кластеры и открывает самый затратный сеанс', () => {
  const a = {userName:'Иван',infobaseId:1,cpuTimeLast5Min:1000};
  const b = {...a,cpuTimeLast5Min:3000};
  const samples = [{key:'a',sessions:[a,b,{...a,infobaseId:2},{...a,userName:'Пётр'}]},{key:'b',sessions:[a]}];
  const rank = monitorRank(samples,'user','cpu');
  assert.equal(rank.length,4);
  assert.equal(rank[0].cpu,4);
  assert.equal(rank[0].top,b);
  assert.equal(monitorRank(samples,'base','cpu')[0].cpu,5);
});

test('История ограничена, различает пропуск и ноль, удаляет ушедшие кластеры', () => {
  for (let i=0;i<121;i++) monitorCapture(new Map([['a',{sessions:[],complete:i<120,ms:i}]]));
  const history=monitorHistory.get('a');
  assert.equal(history.length,120);
  assert.equal(history[0].ms,1);
  assert.equal(history.at(-1).complete,false);
  assert.equal(history.at(-2).cpu,0);
  monitorCapture(new Map());
  assert.equal(monitorHistory.size,0);
});
