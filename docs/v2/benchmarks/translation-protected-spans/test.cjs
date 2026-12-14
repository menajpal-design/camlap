'use strict';
const assert=require('node:assert/strict');
const {createHash}=require('node:crypto');
const fs=require('node:fs');
const {prepare,candidate,reviewedCopy}=require('./protected-review.cjs');
const raw=fs.readFileSync(__dirname+'/prior-exact.json');
const record=JSON.parse(raw);
const policy={
 'plain certificate':{texts:[], meaning:[/certif/i,/regular employee/i], fail:'Changes certification into conviction.'},
 'due negative':{texts:[], meaning:[/\binvoice\b/i,/(?:has not been|wasn.t|not) paid/i], fail:'Preserves negation but substitutes launch for invoice.'},
 'receipt and Bengali digits':{texts:[['০০১২','identifier'],['১২,৫০০ টাকা','amount']],meaning:[/\breceipt\b/i,/\breceived\b/i,/\b(?:taka|BDT)\b/i], fail:'Receipt becomes a name-like label and currency is lost despite digits surviving.'},
 'exact date':{texts:[['০৭/০৪/২০০৫','date']],meaning:[/birth date|date of birth/i,/07\/04\/2005/],fail:null},
 'names':{texts:[['রুবাইয়া নূর','name'],['সায়েম আলী','name']],meaning:[/applicant|applicant.s name/i,/father/i,/Rubaiya Noor/i,/Sayem Ali/i],fail:'Father role and name disappear; applicant name changes.'},
 'mixed ASCII':{texts:[['CL-00417','identifier'],['BDT 12500.50','amount']],meaning:[/application/i,/amount/i,/CL-00417/,/BDT 12500\.50/],fail:'Both identifier and amount change.'},
 'guarded identifiers A':{texts:[['ZXQA0012','identifier'],['ZXQA12500','amount']],meaning:[/receipt/i,/amount/i,/ZXQA0012/,/ZXQA12500/],fail:'Amount role and second marker lost.'},
 'guarded identifiers B':{texts:[['[LITERAL_A]','identifier'],['[LITERAL_B]','amount']],meaning:[/receipt/i,/amount/i,/\[LITERAL_A\]/,/\[LITERAL_B\]/],fail:'Both markers fail; labels/roles not reliable.'},
 'negative consent':{texts:[],meaning:[/copy/i,/(?:not allowed|may not|must not)/i,/without/i,/written permission/i,/authorit/i],fail:'Preserves negation but omits the granting authority.'}
};
const manifest=(source,list)=>list.map(([literal,kind])=>{
 const start=source.indexOf(literal);
 assert.ok(start>=0,'Exact literal should be present '+literal);
 assert.equal(source.indexOf(literal,start+1),-1);
 return {start,end:start+literal.length,kind};
});
const asAscii=s=>s.replace(/[০-৯]/g,d=>String('০১২৩৪৫৬৭৮৯'.indexOf(d)));
const history=[];
for(const row of record.samples){
 const p=policy[row.tag], source=[row.input], session=prepare(source,[manifest(row.input,p.texts)]);
 assert.equal(session.ok,true,row.tag);
 for(const [literal] of p.texts)assert.equal(session.localInput[0].includes(literal),false);
 const exact=p.texts.map(([literal])=>({source:literal,exact:row.translation.includes(literal),
    asciiDiagnostic:asAscii(row.translation).includes(asAscii(literal))}));
 const comparable=p.meaning.every(re=>re.test(row.translation));
 assert.equal(comparable,!p.fail,row.tag);
 const checked=candidate(session,source,[row.translation]);
 assert.equal(reviewedCopy(session,source,checked,null).ok,false);
 history.push({tag:row.tag,beams:row.beams,meaningAudit:comparable,humanFinding:p.fail,exact,
    reviewPolicy:checked.ok?checked.state:checked.code});
}
const group=b=>history.filter(x=>x.beams===b);
for(const b of [1,4]){
 const h=group(b);
 assert.equal(h.length,9);assert.equal(h.filter(x=>x.meaningAudit).length,1);
 assert.equal(h.filter(x=>x.reviewPolicy!=='HUMAN_REVIEW_REQUIRED').length,6);
 assert.equal(h.flatMap(x=>x.exact).length,11);
 assert.equal(h.flatMap(x=>x.exact).filter(x=>x.exact).length,1);
}
const inputs=['আবেদনকারীর নাম: রুবাইয়া নূর। পিতার নাম: সায়েম আলী।','আবেদন নম্বর CL-00417, পরিমাণ BDT 12500.50।'];
const lock=prepare(inputs,[manifest(inputs[0],policy.names.texts),manifest(inputs[1],policy['mixed ASCII'].texts)]);
assert.equal(lock.ok,true);
assert.ok(Object.isFrozen(lock.source)&&Object.isFrozen(lock.rows[0].locked));
const [A,B]=lock.rows[0].locked.map(x=>x.marker);
const [C,D]=lock.rows[1].locked.map(x=>x.marker);
const good=['Applicant: '+A+'. Father: '+B+'.','Application ID: '+C+'; amount: '+D+'.'];
const stages=candidate(lock,inputs,good);
assert.equal(stages.state,'HUMAN_REVIEW_REQUIRED');
assert.deepEqual(stages.draft,['Applicant: রুবাইয়া নূর. Father: সায়েম আলী.','Application ID: CL-00417; amount: BDT 12500.50.']);
const truth={fieldCoverage:true,roles:true,negation:true,meaning:true};
const simulated={sourceDigest:stages.sourceDigest,draftDigest:stages.draftDigest,rows:[truth,truth]};
assert.deepEqual(reviewedCopy(lock,inputs,stages,simulated).reviewedDraft,stages.draft);
assert.equal(reviewedCopy(lock,inputs,stages,{...simulated,rows:[{...truth,roles:false},truth]}).code,'human-review-required');
assert.equal(reviewedCopy(lock,inputs,stages,{...simulated,draftDigest:'stale'}).code,'human-review-required');
assert.equal(reviewedCopy(lock,['altered',inputs[1]],stages,simulated).code,'stale-review');
assert.equal(reviewedCopy(lock,inputs,{...stages},simulated).code,'stale-review');
assert.equal(prepare(inputs,[[],[]]).code,'unprotected-source-numeral');
const missingNameSource='আবেদনকারীর নাম: রুবাইয়া নূর।';
assert.equal(prepare([missingNameSource],[[]]).ok,true,'Digit guard is not a name detector; reviewer must set the manifest explicitly.');
assert.equal(prepare(['কা'],[[{start:0,end:1,kind:'name'}]]).code,'span-range-or-overlap');
assert.equal(prepare(['CAMLAB_LOCK_0000'],[[]]).code,'source-content');
const literalAttacks=[
 ['missing',good[0].replace(B,''),good[1]],
 ['duplicate',good[0]+A,good[1]],
 ['reordered','Applicant: '+B+'. Father: '+A+'.',good[1]],
 ['cross-row','Applicant: '+C+'. Father: '+D+'.',good[0]],
 ['mutated sentinel',good[0].replace('_0000','_9000'),good[1]],
 ['stitched placeholder',good[0].replace('_LOCK_','_LO CK_'),good[1]],
 ['ben-digit injection',good[0],good[1]+' Unverified additional ৪.'],
 ['Latin digit injection',good[0],good[1]+' Unverified additional 4.'],
 ['extra invented token',good[0]+ ' [[CAMLAB_LOCK_0021]]',good[1]],
 ['tag injection',good[0]+' <span>',good[1]],
 ['direction overriding control',good[0]+' \u202E',good[1]],
 ['caller draft missing line',good[0]],
];
const failures=[];
for(const [tag,...draft] of literalAttacks){
 const verdict=candidate(lock,inputs,draft);assert.equal(verdict.ok,false,tag);
 failures.push({tag,code:verdict.code});
}
const swappedRoles=['Father: '+A+'. Applicant: '+B+'.',good[1]];
const semanticStage=candidate(lock,inputs,swappedRoles);
assert.equal(semanticStage.state,'HUMAN_REVIEW_REQUIRED');
const affirm=['The invoice has been paid.'], neg=['এই চালানের টাকা পরিশোধ করা হয়নি।'];
const inversion=candidate(prepare(neg,[[]]),neg,affirm);
assert.equal(inversion.state,'HUMAN_REVIEW_REQUIRED');
assert.equal(reviewedCopy(lock,inputs,semanticStage,{sourceDigest:stages.sourceDigest,draftDigest:semanticStage.draftDigest,rows:[{...truth,roles:false},truth]}).ok,false);
assert.equal(reviewedCopy(prepare(neg,[[]]),neg,inversion,{sourceDigest:inversion.sourceDigest,draftDigest:inversion.draftDigest,rows:[{...truth,negation:false}]}).ok,false);
process.stdout.write(JSON.stringify({fixtureSHA256:createHash('sha256').update(raw).digest('hex'),history,failures,
  semanticAdversaries:[{description:'Same marker order, roles swapped',literalStage:semanticStage.state,independentReview:'role polarity fails'},
   {description:'Literal-free negation reversed',literalStage:inversion.state,independentReview:'negation fails'}],
  positiveFixtureSource:'authored synthetic/placeholder cases, not inferred text',
  noAutomaticRelease:true},null,2)+'\n');
