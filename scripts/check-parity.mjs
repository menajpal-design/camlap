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
