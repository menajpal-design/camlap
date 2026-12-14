import assert from 'node:assert/strict';
import {readFileSync, readdirSync, existsSync} from 'node:fs';
import {join} from 'node:path';
import {fileURLToPath} from 'node:url';
import {execFileSync} from 'node:child_process';
const root = fileURLToPath(new URL('../', import.meta.url));
const read = name => readFileSync(join(root,name),'utf8');
const folder = name => readdirSync(join(root,name));
const html = read('index.html');
const ids = [...html.matchAll(/\sid="([^"]+)"/g)].map(m=>m[1]);
assert.equal(new Set(ids).size, ids.length, 'duplicate web element IDs');
for (const match of html.matchAll(/<(?:script|link)\b[^>]*?(?:src|href)="([^"]+)"/g)) {
  const path = match[1].split(/[?#]/,1)[0];
  if (path.startsWith('./') || /^(?:assets|css|js)\//.test(path)) {
    assert.ok(existsSync(join(root,path)), 'missing local web dependency: '+path);
  }
}
const pngDimensions = filename => {
  const raw = readFileSync(join(root,filename));
  assert.equal(raw.subarray(0,8).toString('hex'), '89504e470d0a1a0a', filename);
  assert.equal(raw.subarray(12,16).toString(), 'IHDR', filename);
  return [raw.readUInt32BE(16), raw.readUInt32BE(20)];
};
const pwaIcons = JSON.parse(read('manifest.json')).icons;
for (const icon of pwaIcons) assert.equal(pngDimensions(icon.src).join('x'), icon.sizes, icon.src);
assert.deepEqual(pwaIcons.map(icon=>icon.sizes), ['192x192','512x512']);
const res='android/app/src/main/res/';
for (const [density,size] of [['mdpi',48],['hdpi',72],['xhdpi',96],['xxhdpi',144],['xxxhdpi',192]]) {
  assert.deepEqual(pngDimensions(res+'mipmap-'+density+'/ic_launcher.png'), [size,size]);
}
assert.deepEqual(pngDimensions(res+'drawable/ic_camlab_foreground.png'), [432,432]);
const ico=readFileSync(join(root,'desktop/camlab.ico'));
assert.equal(ico.readUInt32LE(0), 65536, 'Windows ICO header');
const iconCount=ico.readUInt16LE(4);
assert.equal(iconCount,7);
const icoSizes=[];
for (let icon=0; icon<iconCount; icon++) {
  const at=6+16*icon;
  assert.equal(ico[at],ico[at+1],'square Windows icon');
  icoSizes.push(ico[at] || 256);
  const length=ico.readUInt32LE(at+8), start=ico.readUInt32LE(at+12);
  assert.ok(length>0 && start>=6+16*iconCount && start+length<=ico.length,'complete Windows icon image');
}
assert.deepEqual(icoSizes,[256,128,64,48,32,24,16]);
const jsPaths = folder('js').filter(p=>p.endsWith('.js')).map(p=>join('js',p));
for (const file of jsPaths) execFileSync(process.execPath,['--check',join(root,file)],{stdio:'inherit'});
const layoutPath = 'android/app/src/main/res/layout/';
const androidLayouts = folder(layoutPath).filter(p=>p.endsWith('.xml'));
const allIds=new Set();
for (const file of androidLayouts) {
  const layoutIds=[...read(layoutPath+file).matchAll(/android:id="@\+id\/([a-zA-Z0-9_]+)"/g)].map(m=>m[1]);
  assert.equal(new Set(layoutIds).size,layoutIds.length,'duplicate Android view ID in '+file);
  for (const id of layoutIds) allIds.add(id);
}
const valuesPath='android/app/src/main/res/values/';
for (const file of folder(valuesPath).filter(p=>p.endsWith('.xml'))) {
  for (const match of read(valuesPath+file).matchAll(/<item\b[^>]*type="id"[^>]*name="([^"]+)"/g)) allIds.add(match[1]);
}
const javaPath='android/app/src/main/java/com/camlab/studio/';
for (const file of folder(javaPath).filter(p=>p.endsWith('.java'))) {
  for (const match of read(javaPath+file).matchAll(/(?<!android\.)\bR\.id\.([A-Za-z0-9_]+)/g)) {
    assert.ok(allIds.has(match[1]),'missing Android view ID in '+file+': '+match[1]);
  }
}
const manifest=read('android/app/src/main/AndroidManifest.xml');
assert.doesNotMatch(manifest,/android\.permission\.INTERNET/,'native Android should not require Internet access');
assert.ok(existsSync(join(root,'desktop/CamLabDesktop.csproj')),'desktop build entry missing');
console.log(`Static checks passed: ${jsPaths.length} web scripts and ${androidLayouts.length} Android layouts. Not a runtime parity test.`);
