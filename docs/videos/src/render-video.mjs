import {render} from '../../screenshots/src/render-screenshots.mjs';
import {spawn,execFileSync} from 'node:child_process';
import {once} from 'node:events';
import {join} from 'node:path';
const base=join(import.meta.dirname,'..','mockup-walkthrough'),DURATION_SEC=15;
await render(async page=>{
 await page.goto(new URL('walkthrough.html',import.meta.url).href);
 const ff=spawn('ffmpeg',['-loglevel','error','-y','-framerate','30','-f','image2pipe','-c:v','png','-i','-','-c:v','libx264','-pix_fmt','yuv420p','-crf','22','-movflags','+faststart',base+'.mp4'],{stdio:['pipe','inherit','inherit']});
 const done=once(ff,'close');
 for(let i=0;i<30*DURATION_SEC;i++){
  await page.evaluate(t=>window.seekWalkthrough(t),i/30);
  if(!ff.stdin.write(await page.screenshot()))await once(ff.stdin,'drain');
 }
 ff.stdin.end();if((await done)[0])throw Error('Video encoding failed');
});
execFileSync('ffmpeg',['-loglevel','error','-y','-i',base+'.mp4','-vf','fps=12,scale=640:-1:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse=dither=bayer','-loop','0',base+'.gif']);
