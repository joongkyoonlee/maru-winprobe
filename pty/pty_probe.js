// Maru 터미널(node-pty) 실측 프로브. Node와 Electron(ELECTRON_RUN_AS_NODE=1) 양쪽에서 같은 파일을 실행한다.
// Windows에서는 ConPTY + powershell.exe, 그 외에는 bash로 시험한다.
// 사용: node pty_probe.js [결과폴더] [라벨]
const fs = require('fs'); const path = require('path'); const os = require('os');
const outDir = process.argv[2] || path.join(process.cwd(), 'results');
const label = process.argv[3] || (process.versions.electron ? 'electron' : 'node');
fs.mkdirSync(outDir, { recursive: true });
const results = [];
const rec = (id, name, pass, detail) => { const status = pass === null ? 'SKIP' : pass ? 'PASS' : 'FAIL'; results.push({ id, name, status, detail }); console.log(`[${status}] ${id} ${name} - ${detail}`); };
const env = `${os.platform()}-${os.arch()}, node ${process.version}, electron ${process.versions.electron || '-'}, modules ABI ${process.versions.modules}`;
function finish() {
  const c = s => results.filter(r => r.status === s).length;
  fs.writeFileSync(path.join(outDir, `pty-${label}.json`), JSON.stringify({ probe: `pty-${label}`, env, pass: c('PASS'), fail: c('FAIL'), skip: c('SKIP'), results }, null, 1));
  console.log(`RESULT pty-${label} PASS=${c('PASS')} FAIL=${c('FAIL')} SKIP=${c('SKIP')}`);
  process.exit(c('FAIL') ? 1 : 0);
}
let pty;
try { pty = require('node-pty'); rec('P1', 'node-pty 로드', true, `${env}, node-pty ${require('node-pty/package.json').version}`); }
catch (e) { rec('P1', 'node-pty 로드', false, `${env}: ${e.code || ''} ${String(e.message).split('\n')[0]}`); finish(); }

const isWin = os.platform() === 'win32';
const shell = isWin ? 'powershell.exe' : 'bash';
const shellArgs = isWin ? ['-NoLogo', '-NoProfile'] : ['--norc', '--noprofile'];

function run(cmds, opts = {}) {
  return new Promise((resolve) => {
    const p = pty.spawn(shell, shellArgs, { name: 'xterm-256color', cols: 80, rows: 24, cwd: os.homedir(), env: process.env });
    let out = ''; let done = false; p.onData(d => out += d);
    const t0 = Date.now();
    const guard = setTimeout(() => { if (!done) { done = true; try { p.kill(); } catch (_) {} resolve({ out, exitCode: null, timedOut: true, pid: p.pid, ms: Date.now() - t0 }); } }, opts.timeout || 25000);
    p.onExit(({ exitCode, signal }) => { if (done) return; done = true; clearTimeout(guard); resolve({ out, exitCode, signal, timedOut: false, pid: p.pid, ms: Date.now() - t0 }); });
    if (opts.onStart) opts.onStart(p);
    // 셸이 뜰 시간을 준 뒤 한 줄씩 입력(Windows PowerShell은 시작이 느리다)
    let i = 0; const next = () => { if (i < cmds.length) { p.write(cmds[i++] + '\r'); setTimeout(next, isWin ? 700 : 400); } };
    setTimeout(next, isWin ? 2000 : 500);
  });
}

(async () => {
  const ttyCmd = isWin ? 'Write-Output ("REDIR=" + [Console]::IsOutputRedirected)' : '[ -t 1 ] && echo TTY_YES || echo TTY_NO';
  const r1 = await run(['echo MARU_PTY_OK', ttyCmd, 'echo 한글출력테스트', 'exit 7']);
  rec('P2', '명령 실행·출력 수신', r1.out.includes('MARU_PTY_OK'), `pid=${r1.pid}, ${r1.ms}ms, timedOut=${r1.timedOut}`);
  rec('P3', 'TTY로 인식(파이프 아님)', isWin ? r1.out.includes('REDIR=False') : r1.out.includes('TTY_YES'), isWin ? 'IsOutputRedirected=False 기대' : '[ -t 1 ] 기대');
  // 입력 에코와 출력 양쪽에 문자열이 나오므로 2회 이상 등장해야 출력까지 정상
  const koCount = r1.out.split('한글출력테스트').length - 1;
  rec('P4', '한글 입력·출력 깨짐 없음', koCount >= 2, `등장 횟수=${koCount}(입력 에코+출력 = 2 기대)`);
  rec('P5', '종료코드 전달', r1.exitCode === 7, `exitCode=${r1.exitCode}`);
  const r2 = await run([isWin ? 'Write-Output ("COLS=" + $Host.UI.RawUI.WindowSize.Width)' : 'echo COLS=$(tput cols)', 'exit'], { onStart: p => setTimeout(() => p.resize(132, 40), isWin ? 1500 : 300) });
  rec('P6', '창 크기 변경 반영(132열)', /COLS=132/.test(r2.out), (r2.out.match(/COLS=\d+/g) || []).join(','));
  const r3 = await new Promise(res => { const p = pty.spawn(shell, shellArgs, { cols: 80, rows: 24 }); const t0 = Date.now(); const g = setTimeout(() => res({ timedOut: true }), 10000); p.onExit(e => { clearTimeout(g); res({ ...e, ms: Date.now() - t0 }); }); setTimeout(() => p.kill(), 1500); });
  rec('P7', '강제 종료(kill) 후 종료 이벤트', !r3.timedOut, r3.timedOut ? '10초 안에 onExit 없음' : `exitCode=${r3.exitCode} signal=${r3.signal} ${r3.ms}ms`);
  finish();
})();
