const { chromium }=require('playwright');
const assert=require('node:assert/strict');
const fs=require('node:fs');
(async()=>{
    const browser=await chromium.launch({executablePath:process.env.CHROME,args:['--no-sandbox']});
    const origin='http://127.0.0.1:48207';
    const report={requestsOutsideLocal:[],networkAttemptsAfterOffline:[],results:[]};
    try{
        const context=await browser.newContext();
        let offline=false;
        await context.route('**/*',route=>{
            const url=new URL(route.request().url());
            if(url.origin!==origin){report.requestsOutsideLocal.push(url.href);return route.abort();}
            if(offline){report.networkAttemptsAfterOffline.push(url.href);return route.abort();}
            return route.continue();
        });
        const page=await context.newPage();
        await page.goto(origin+'/browser.html');
        await page.evaluate(()=>prepare());
        offline=true;
        await context.setOffline(true);
        await page.reload();
        report.session=await page.evaluate(()=>start());
        for(const name of ['flat','smooth']) report.results.push(await page.evaluate(name=>runFixture(name),name));
        assert.deepEqual(report.requestsOutsideLocal,[]);
        assert.deepEqual(report.networkAttemptsAfterOffline,[]);
    }catch(error){report.failure=String(error);process.exitCode=1;}
    finally{
        await browser.close();
        fs.writeFileSync('results/browser-run.json',JSON.stringify(report,null,2));
        console.log(JSON.stringify(report,null,2));
    }
})().catch(e=>{console.error(e);process.exitCode=1;});
