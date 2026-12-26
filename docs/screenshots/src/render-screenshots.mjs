import {pathToFileURL,fileURLToPath} from 'node:url';
import {join} from 'node:path';
import {readdirSync} from 'node:fs';
const {chromium}=await import(process.env.PLAYWRIGHT_CORE?pathToFileURL(join(process.env.PLAYWRIGHT_CORE,'index.mjs')).href:'playwright-core');
export async function render(fn){
 const browser=await chromium.launch({executablePath:process.env.CHROME_PATH});
 try {await fn(await browser.newPage({viewport:{width:1280,height:720}}))} finally {await browser.close()}
}
if(process.argv[1]===fileURLToPath(import.meta.url))await render(async page=>{
 for(const name of readdirSync(import.meta.dirname).filter(n=>n.endsWith('.html'))){
  await page.goto(new URL(name,import.meta.url).href);
  const errors=await page.evaluate(()=>[...document.querySelectorAll('article,.row>*')].filter(el=>{const r=el.getBoundingClientRect(),w=el.closest('main').getBoundingClientRect();return r.right>w.right||r.bottom>w.bottom}).map(el=>el.tagName));
  if(errors.length)throw Error(errors.join());
  await page.screenshot({path:join(import.meta.dirname,'..',name.replace('.html','.png'))});console.log(name);
 }
});
