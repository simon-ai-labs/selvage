const fs = require('fs'), { spawn } = require('child_process');
const log = (n, d) => fs.appendFileSync(`C:\\relay\\${n}.txt`, d);
fs.mkdirSync('C:\\relay', { recursive: true });
log('start', JSON.stringify({ argv: process.argv, cwd: process.cwd(), dotnet: Object.fromEntries(Object.entries(process.env).filter(([k]) => /^(dotnet|coreclr|cor_|path$|selvage|ms|vs)/i.test(k))) }, null, 1));
const p = spawn('dotnet', process.argv.slice(2), { stdio: 'pipe' });
process.stdin.on('data', d => { log('in', d); p.stdin.write(d); }); process.stdin.on('end', () => p.stdin.end());
p.stdout.on('data', d => { log('out', d); process.stdout.write(d); }); p.stderr.on('data', d => log('err', d));
p.on('exit', c => { log('start', `\nexit ${c}`); process.exit(c); });
