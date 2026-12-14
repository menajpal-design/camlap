'use strict';
// Research-only protected-span contract. This module contains no translator,
// app hook, transports, document persistence or default model. Node builtin only.
const {createHash}=require('node:crypto');
const reserved=/CAMLAB_LOCK_|\[\[|\]\]/i;
const forbidden=/[\p{Cc}\u202A-\u202E\u2066-\u2069]/u;
const numerals=/\p{Number}/u;
const token=i=>'[[CAMLAB_LOCK_'+String(i).padStart(4,'0')+']]';
const sha=value=>createHash('sha256').update(JSON.stringify(value),'utf8').digest('hex');
const fail=code=>({ok:false,code});
const string=(text,max)=>typeof text==='string'&&!!text.trim()&&text.length<=max&&!forbidden.test(text);
const segmenter=new Intl.Segmenter('bn',{granularity:'grapheme'});
const freeze=value=>Object.freeze(value);
const sessions=new WeakSet(), drafts=new WeakMap();
function prepare(source,manifests){
    // A reviewed list of source spans, one per line, is required. Offsets are
    // UTF-16 at full grapheme boundaries, never normalized before reinsertion.
    if(!Array.isArray(source)||!Array.isArray(manifests)||!source.length||source.length>120||source.length!==manifests.length)return fail('source-shape');
    if(Array.from(source).some(line=>!string(line,1500)||reserved.test(line)))return fail('source-content');
    let serial=0;
    const rows=[];
    for(let row=0;row<source.length;row++){
        const line=source[row], manifest=manifests[row];
        if(!Array.isArray(manifest)||manifest.length>40)return fail('manifest-shape');
        const boundaries=new Set([...segmenter.segment(line)].map(g=>g.index));boundaries.add(line.length);
        let from=0, masked='';
        const locked=[];
        for(const item of manifest){
            const {start,end,kind}=item||{};
            if(!['amount','date','identifier','name','literal'].includes(kind))return fail('unknown-span-type');
            if(!Number.isInteger(start)||!Number.isInteger(end)||start<from||end<=start||!boundaries.has(start)||!boundaries.has(end))return fail('span-range-or-overlap');
            const visible=line.slice(from,start), literal=line.slice(start,end);
            if(numerals.test(visible))return fail('unprotected-source-numeral');
            if(!literal.trim() || literal.trim()!==literal)return fail('empty-span');
            const marker=token(serial++);
            masked+=visible+marker;
            locked.push(freeze({marker,literal,kind,start,end}));
            from=end;
        }
        const ending=line.slice(from);
        if(numerals.test(ending))return fail('unprotected-source-numeral');
        rows.push(freeze({masked:masked+ending,locked:freeze(locked)}));
    }
    const session=freeze({ok:true,source:freeze(source.slice()),sourceDigest:sha(source),rows:freeze(rows),
        // Only this array may be passed to an explicitly chosen local engine.
        localInput:freeze(rows.map(r=>r.masked))});
    sessions.add(session);
    return session;
}
function candidate(session,sourceNow,translatedRows){
    if(!sessions.has(session) || !Array.isArray(sourceNow) || sha(sourceNow)!==session.sourceDigest)return fail('stale-source');
    if(!Array.isArray(translatedRows)||translatedRows.length!==session.rows.length ||
        Array.from(translatedRows).some(line=>!string(line,3000)))return fail('target-shape');
    const restoredRows=[];
    for(let i=0;i<session.rows.length;i++){
        const row=translatedRows[i], expected=session.rows[i].locked;
        const found=[...row.matchAll(/\[\[CAMLAB_LOCK_\d{4}\]\]/g)];
        if(found.length!==expected.length||found.some((m,j)=>m[0]!==expected[j].marker))return fail('marker-loss-duplicate-reorder-or-cross-row');
        const residue=row.replace(/\[\[CAMLAB_LOCK_\d{4}\]\]/g,'');
        if(numerals.test(residue)||reserved.test(residue)||/[<>]/.test(residue))return fail('untrusted-target-literal-or-markup');
        if(!/\p{Script=Latin}/u.test(residue))return fail('no-target-prose');
        const restored=row.replace(/\[\[CAMLAB_LOCK_\d{4}\]\]/g,(_,offset)=>{
            const j=found.findIndex(m=>m.index===offset);
            return expected[j].literal;
        });
        restoredRows.push(restored);
    }
    const staged=freeze({ok:true,state:'HUMAN_REVIEW_REQUIRED',sourceDigest:session.sourceDigest,draftDigest:sha(restoredRows),
        // For side-by-side review only. Not an export or approval.
        draft:freeze(restoredRows)});
    drafts.set(staged,session);
    return staged;
}
function reviewedCopy(session,sourceNow,staged,review){
    if(!sessions.has(session)||drafts.get(staged)!==session||!Array.isArray(sourceNow)||
        !Array.isArray(staged.draft)||sha(staged.draft)!==staged.draftDigest||
        session.sourceDigest!==staged.sourceDigest||sha(sourceNow)!==staged.sourceDigest)return fail('stale-review');
    // Caller must be a separate real local review widget (not a model). No UI
    // or authenticated reviewer exists in this prototype. A field checklist
    // doesn't infer semantics; all independent human checks remain mandatory.
    if(review?.sourceDigest!==staged.sourceDigest||review?.draftDigest!==staged.draftDigest||
        !Array.isArray(review.rows)||review.rows.length!==staged.draft.length||
        Array.from(review.rows).some(row=>!row||['fieldCoverage','roles','negation','meaning'].some(key=>row[key]!==true)))
        return fail('human-review-required');
    return {ok:true,reviewedDraft:staged.draft.slice()};
}
module.exports={prepare,candidate,reviewedCopy};
