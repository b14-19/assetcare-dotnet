'use strict';
const $ = (id) => document.getElementById(id);
const state = { assets: [], orders: [], page: 'overview' };
const slug = (s) => s.toLowerCase().replace(/\s+/g, '-');
const el = (tag, text, cls) => {
  const node = document.createElement(tag);
  if (text != null) node.textContent = text;
  if (cls) node.className = cls;
  return node;
};
function btn(text, onclick, cls = 'small-btn') {
  const node = el('button', text, cls); node.type = 'button'; node.addEventListener('click', onclick); return node;
}
function badge(status) { return el('span', status, 'pill ' + slug(status)); }
function cell(...nodes) {
  const td = el('td'); for (const node of nodes) td.append(typeof node === 'string' ? document.createTextNode(node) : node); return td;
}
function date(s) {
  return s ? new Intl.DateTimeFormat('en-GB',{ dateStyle: 'medium',timeZone:'UTC' }).format(new Date(s + 'T00:00:00Z')) : 'Not scheduled';
}
async function api(path, options = {}) {
  const response = await fetch('/api' + path, { ...options, headers: { 'Content-Type': 'application/json', ...options.headers } });
  if (!response.ok) {
    const payload = await response.json().catch(() => ({})); throw new Error(payload.title || 'Request failed (' + response.status + ')');
  }
  return response.status === 204 ? null : response.json();
}
function qs(entries) { return '?' + new URLSearchParams(entries).toString(); }
let toastTimer;
function toast(message) { clearTimeout(toastTimer); $('toast').textContent = message; $('toast').hidden = false; toastTimer = setTimeout(()=>$('toast').hidden=true, 3200); }
function error(message) { $('error').textContent = message; $('error').hidden = !message; }
function connection(connected) { const mark=el('i'); mark.style.background=connected?'#55c69a':'#ce755f'; $('api-status').replaceChildren(mark, document.createTextNode(connected?' API connected':' API unavailable')); }
function go(page) {
  state.page = page;
  document.querySelectorAll('.view').forEach(view => view.hidden = view.id !== page);
  document.querySelectorAll('.nav').forEach(n => { n.classList.toggle('active', n.dataset.page === page); n.setAttribute('aria-current', n.dataset.page===page?'page':'false'); });
  $('page-title').textContent = {overview:'Overview',assets:'Asset directory',orders:'Work orders'}[page];
  location.hash = page; refresh().catch(e => error(e.message));
}
function metric(label,value,hint,alert) {
  const node=el('div',null,'metric'+(alert?' alert':'')); node.append(el('div',label,'label'),el('strong',String(value)),el('small',hint)); return node;
}
function bars(id, data) {
  const container = $(id); container.replaceChildren(); const total = data.reduce((s,x)=>s+x.count,0) || 1;
  data.forEach(x=>{ const row=el('div',null,'bar-row'); const track=el('div',null,'bar-track'); const fill=el('div',null,'bar-fill '+slug(x.status)); fill.style.width=(100*x.count/total)+'%'; track.append(fill); row.append(el('span',x.status), track,el('span',String(x.count))); container.append(row); });
}
async function overview() {
  const d = await api('/dashboard');
  $('metrics').replaceChildren(metric('Total assets',d.totalAssets,d.operationalAssets+' operational'),metric('Active work orders',d.activeOrders,'Open and in progress'),metric('Overdue',d.overdueOrders,'Requires attention',d.overdueOrders>0),metric('Critical priority',d.criticalOrders,'Active urgent tasks',d.criticalOrders>0));
  bars('health',d.assetHealth);bars('flow',d.orderFlow); $('upcoming').replaceChildren();
  for(const a of d.upcomingService){ const row=el('div',null,'service-item');const name=el('div');name.append(el('strong',a.name),el('small',a.code+' · '+a.location));row.append(name,badge(a.status),el('span',date(a.nextService),'subtle'));$('upcoming').append(row); }
  if(!d.upcomingService.length)$('upcoming').append(el('p','No services scheduled.','empty'));
}
function emptyRow(body, cols, message) { const row=el('tr'); const td=el('td',message,'empty'); td.colSpan=cols; row.append(td);body.append(row); }
async function assets() {
  const records=await api('/assets'+qs({q:$('asset-query').value,status:$('asset-status').value}));
  const body=$('asset-rows');body.replaceChildren();$('asset-count').textContent=records.length+' assets';
  for(const a of records){const row=el('tr');const actions=cell(btn('Edit',()=>assetEditor(a)),btn('Remove',async()=>{if(!confirm('Remove '+a.name+'? Assets linked to work orders cannot be removed.'))return;try{await api('/assets/'+a.id,{method:'DELETE'});toast('Asset removed');await refresh();}catch(e){error(e.message);}},'small-btn danger'));
  row.append(cell(el('strong',a.name),el('small',a.code)),cell(a.location),cell(badge(a.status)),cell(date(a.nextService)),actions);body.append(row);}
  if(!records.length)emptyRow(body,5,'No equipment matches your filters.');
}
async function orders(){
  const records=await api('/work-orders'+qs({q:$('order-query').value,status:$('order-status').value,priority:$('order-priority').value})); const byId=new Map(state.assets.map(a=>[a.id,a])); const body=$('order-rows');body.replaceChildren();$('order-count').textContent=records.length+' work orders';
  for(const o of records){const row=el('tr');const actions=cell();if(o.status!=='Completed'){actions.append(btn('Edit',()=>orderEditor(o)));const next=o.status==='Open'?'In progress':'Completed';actions.append(btn(o.status==='Open'?'Start':'Complete',async()=>{try{await api('/work-orders/'+o.id+'/status',{method:'PATCH',body:JSON.stringify({status:next})});toast('Work order '+next.toLowerCase());await refresh();}catch(e){error(e.message);}}));}else actions.textContent='Closed';
    const dueDate=cell(date(o.dueDate)); if(o.status!=='Completed' && o.dueDate<new Date().toISOString().slice(0,10))dueDate.append(el('small',' · Overdue','error-text'));
    row.append(cell(el('strong',o.title),el('small',byId.get(o.assetId)?.name || 'Unknown asset')),cell(o.assignee),cell(badge(o.priority)),cell(badge(o.status)),dueDate,actions);body.append(row);
  }if(!records.length) emptyRow(body,6,'No work orders match your filters.');
}
let generation = 0;
async function refresh() {
  const current=++generation;error('');
  let all; try { all=await api('/assets'); connection(true); } catch(e) { connection(false); throw e; }
  if(current!==generation)return;
  state.assets=all;
  if(state.page==='overview')await overview();else if(state.page==='assets')await assets();else await orders();
}
function field(label,name,value,options){
  const wrapper=el('label',label);const input=el(options?'select':'input'); input.name=name;input.required=true;
  if(options){for(const option of options){const opt=el('option',typeof option==='string'?option:option.text);opt.value=typeof option==='string'?option:option.value;input.append(opt);}}
  else input.type=(name==='nextService'||name==='dueDate')?'date':'text';
  if(name==='nextService')input.required=false;
  if(value!=null)input.value=value;wrapper.append(input);return wrapper;
}
let saveCurrent;
function openEditor(title,fields,save){$('dialog-title').textContent=title;$('form-fields').replaceChildren(...fields);$('form-error').hidden=true;saveCurrent=save;$('editor').showModal();}
function assetEditor(a){
  openEditor(a?'Edit asset':'Add equipment',[field('Asset code','code',a?.code),field('Equipment name','name',a?.name),field('Facility / location','location',a?.location),field('Status','status',a?.status||'Operational',['Operational','Maintenance','Offline']),field('Next scheduled service (optional)','nextService',a?.nextService)], data=>api('/assets'+(a?'/'+a.id:''),{method:a?'PUT':'POST',body:JSON.stringify({...data,nextService:data.nextService||null})}));
}
function orderEditor(o){
  if(!state.assets.length){error('Add an asset before creating a work order.');return;}
  const options=state.assets.map(a=>({text:a.code+' — '+a.name,value:a.id}));
  openEditor(o?'Edit work order':'New work order',[field('Asset','assetId',o?.assetId||options[0].value,options),field('Service task','title',o?.title),field('Assigned to','assignee',o?.assignee),field('Priority','priority',o?.priority||'Medium',['Low','Medium','High','Critical']),field('Due date','dueDate',o?.dueDate||new Date().toISOString().slice(0,10))],data=>api('/work-orders'+(o?'/'+o.id:''),{method:o?'PUT':'POST',body:JSON.stringify(data)}));
}
$('editor-form').addEventListener('submit',async e=>{e.preventDefault();const save=$('submit-edit');save.disabled=true;try{await saveCurrent(Object.fromEntries(new FormData(e.target)));$('editor').close();toast('Changes saved');await refresh();}catch(err){$('form-error').textContent=err.message;$('form-error').hidden=false;}finally{save.disabled=false;}});
['close-dialog','cancel-edit'].forEach(id=>$(id).addEventListener('click',()=>$('editor').close()));
$('new-asset').addEventListener('click',()=>assetEditor());
['new-order','new-order-secondary'].forEach(id=>$(id).addEventListener('click',()=>orderEditor()));
document.querySelectorAll('[data-page]').forEach(button=>button.addEventListener('click',()=>go(button.dataset.page)));
let pending;
['asset-query','asset-status','order-query','order-status','order-priority'].forEach(id=>$(id).addEventListener('input',()=>{clearTimeout(pending);pending=setTimeout(()=>refresh().catch(e=>error(e.message)),170);}));
const firstPage=location.hash.slice(1);go(['overview','assets','orders'].includes(firstPage)?firstPage:'overview');
