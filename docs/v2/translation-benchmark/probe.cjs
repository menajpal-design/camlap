const { chromium } = require('playwright');
const fs = require('node:fs');
const assert = require('node:assert/strict');

const examples = [
    {tag:'plain certificate', input:'এই মর্মে প্রত্যয়ন করা হচ্ছে যে তিনি নিয়মিত কর্মচারী।', expected:'Certifies that the person is a regular employee.'},
    {tag:'due negative', input:'এই চালানের টাকা পরিশোধ করা হয়নি।', expected:'The invoice has not been paid.'},
    {tag:'receipt and Bengali digits', input:'রসিদ নম্বর ০০১২। ১২,৫০০ টাকা নগদ গ্রহণ করা হয়েছে।', expected:'Receipt no. 0012. 12,500 taka received in cash.'},
    {tag:'exact date', input:'জন্ম তারিখ: ০৭/০৪/২০০৫।', expected:'Date of birth 07/04/2005; no reorder or inferred date.'},
    {tag:'names', input:'আবেদনকারীর নাম: রুবাইয়া নূর। পিতার নাম: সায়েম আলী।', expected:'Applicant: Rubaiya Noor. Father: Sayem Ali; no name substitution.'},
    {tag:'mixed ASCII', input:'আবেদন নম্বর CL-00417, পরিমাণ BDT 12500.50।', expected:'Application no. CL-00417, amount BDT 12500.50.'},
    {tag:'guarded identifiers A', input:'রসিদ নম্বর ZXQA0012। পরিমাণ ZXQA12500 টাকা।', expected:'Exact ZXQA0012 and ZXQA12500 tokens.'},
    {tag:'guarded identifiers B', input:'রসিদ নম্বর [LITERAL_A]। পরিমাণ [LITERAL_B] টাকা।', expected:'Exact [LITERAL_A] and [LITERAL_B] tokens.'},
    {tag:'negative consent', input:'এই কপি কর্তৃপক্ষের লিখিত অনুমতি ছাড়া ব্যবহার করা যাবে না।', expected:'This copy may not be used without the authorities’ written permission.'}
];
(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CHROME, args: ['--no-sandbox'] });
    const origin = 'http://127.0.0.1:48201';
    const report = { samples: [], errors: [], outbound: [], clientTransportAttempts: [] };
    const cdp = await browser.newBrowserCDPSession();
    const currentRssMiB = async () => {
        const { processInfo } = await cdp.send('SystemInfo.getProcessInfo');
        return processInfo.reduce((total, item) => {
            try {
                const match = fs.readFileSync('/proc/' + item.id + '/status', 'utf8').match(/^VmRSS:\s+(\d+) kB/m);
                return total + (match ? Number(match[1]) / 1024 : 0);
            } catch { return total; }
        }, 0);
    };
    try {
        const context = await browser.newContext();
        let offline = false;
        await context.route('**/*', route => {
            const url = new URL(route.request().url());
            if (url.origin !== origin) {
                report.outbound.push(url.href);
                return route.abort();
            }
            if (offline) {
                report.clientTransportAttempts.push(url.href);
                return route.abort();
            }
            return route.continue();
        });
        const page = await context.newPage();
        page.on('pageerror', e => report.errors.push(String(e)));
        await page.goto(origin);
        await page.evaluate(() => prepare());
        offline = true;
        await context.setOffline(true);
        await page.reload();
        report.browser_process_aggregate_rss_before_mib = await currentRssMiB();
        report.initialization_ms = await page.evaluate(() => startInference());
        report.browser_process_aggregate_rss_ready_mib = await currentRssMiB();
        for (const beams of [1, 4]) for (const example of examples) {
            const result = await page.evaluate(async ([source, beams]) => {
                const start = performance.now();
                const [value] = await engine(source, { max_new_tokens: 70, num_beams: beams, do_sample: false });
                return { translation: value.translation_text, ms: performance.now() - start };
            }, [example.input, beams]);
            report.samples.push({ ...example, ...result, beams, rssMiB: await currentRssMiB() });
            console.log(example.tag + ' (beams=' + beams + '): ' + JSON.stringify(result));
        }
        assert.deepEqual(report.outbound, []);
        assert.deepEqual(report.clientTransportAttempts, []);
    } catch (error) {
        report.failure = String(error);
        process.exitCode = 1;
    } finally {
        await browser.close();
        fs.writeFileSync('probe-output.json', JSON.stringify(report, null, 2));
        console.log(JSON.stringify(report, null, 2));
    }
})().catch(error => { console.error(error); process.exitCode=1; });
