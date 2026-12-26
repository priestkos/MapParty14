// Example night using the totals from TrackerTests.TheNightGivesThreeMapsTwoPortalsAndTwoRuns.
const tabs=['Tracker','Run','Stats','History','Achievements','Probe','Settings'];
const heading=(n,label)=>`<h3><b>0${n}</b>${label}</h3>`;
const toggle=(label,on=true)=>`<div class="row"><i class="${on?'on':''}"></i>${label}</div>`;
const table=(names,...rows)=>`<table><tr>${names.split('|').map(x=>`<th>${x}</th>`).join('')}</tr>${rows.map(row=>`<tr>${row.split('|').map(x=>`<td>${x}</td>`).join('')}</tr>`).join('')}</table>`;
const rate=(a,b)=>`${Math.round(a/b*100)} % (${a}/${b})`;
const portal=rate(2,3),final=rate(1,2),gil=(6860+24100+118000).toLocaleString('en-US');
const keys=rows=>rows.map(([k,v])=>`<div class="key">${k}<strong>${v}</strong></div>`).join('');
const scenes=[
 ['Settings','Open /mparty14 and choose what to track',heading(1,'Tracking')+toggle('Record maps, runs and loot automatically')+`<div class="row"><span class="slider">2.0 h</span>End the map night after this many hours without a map</div>`+toggle('Only take map links from party members')+toggle("Keep a player's first link until it is cleared",false)+toggle("Clear a player's link once their map is recorded")+toggle('Highlight links in your zone')+toggle('Highlight the link closest to you')+toggle('“End map night” needs a second click',false)+`<div class="row">Map links by zone: <em>In the window</em> Own window　 Hidden</div>`+toggle('Hide the zone table when no links are posted',true)],
 ['Tracker','Check the party’s maps • * marks an inferred owner',`<p>Map night since 08:28: 3 maps, 2 portals.</p><p><em class="outline">■　End map night</em><small>(?)</small>　<b>＋ Add map</b></p>`+heading(1,'Party')+table('Player|Maps|Portals|Map link','Wol Adventurer|1|1|–','Wol Companion|2*|1|–')+heading(2,'Maps tonight')+`<p><b>↶　Delete last</b>　<small>(?)</small></p>`+table('Time|Owner|Map|Zone|Portal','08:54|Wol Companion *|grade unknown|Elpis|–','08:38|Wol Companion *|grade unknown|Elpis|<u>The Shifting Gymnasion Agonon</u>','08:28|Wol Adventurer|grade unknown|Elpis|<u>The Shifting Gymnasion Agonon</u>')],
 ['Run','Compare portal and final-room rates with their sample sizes',heading(1,'Current run')+`<section>${keys([['Maps opened',3],['Portals spawned',2],['Portal rate',portal],['Dungeon runs',2],['Final rooms reached',1],['Final-room rate',final],['Cleared',final],['Gil (yours)',gil]])}</section><section style="border-color:#dd6574">Timeworn Thief's Maps${keys([['Deciphered (yours)',0],['Opened',0],['Portals',0]])}</section>`],
 ['History','Right-click a night to copy its recap or loot-value split',`<p>1 runs (sessions), 3 maps, 2 dungeon runs in …\\MapParty14\\history.db</p><p><em>Export CSV</em><em>Export JSON</em>　<b>Copy sessions CSV</b></p><p><small>Right-click a night: copy its recap (Discord text or a Markdown table) or the loot-value split.</small></p>`+table('Started|Maps|Portal rate|Final rooms|Thief (opened / portals / finals)|Gil',`2026-12-21 08:28|3|${portal}|${final}|0 / 0 / 0|${gil}`)+`<aside><div>Copy recap (text)</div><div>Copy recap (Markdown table)</div><div>Copy loot-value split</div></aside>`]
];
// The markup below uses fixed local examples only, never chat, game files or external input.
const video=document.body.dataset.scene===undefined;
if(video)document.body.className='video';
document.body.innerHTML='<div class="mockup-banner">Mock-up</div>'+scenes.map(([tab,caption,body])=>`<div class="scene"><main class="${tab==='History'?'short':''}"><header>▾　MapParty14<span>×</span></header><nav>${tabs.map(x=>`<span class="${x===tab?'sel':''}">${x}</span>`).join('')}</nav><article>${body}</article></main></div>`).join('')+'<footer></footer>';
window.seekWalkthrough=t=>{
 const n=video?Math.min(3,Math.floor(t/3.75)):Number(document.body.dataset.scene);
 const mix=video&&n?Math.min(1,(t-3.75*n)/.45):1;
 document.querySelectorAll('.scene').forEach((el,i)=>{el.style.opacity=i===n?mix:i===n-1?1-mix:0});
 document.querySelector('footer').textContent=scenes[mix<.5?n-1:n][1];
 document.querySelector('aside').style.opacity=video?Math.min(1,Math.max(0,(t-12.2)*4)):1;
};
seekWalkthrough(0);
