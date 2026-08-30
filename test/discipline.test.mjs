import { readFileSync } from 'fs';

const src = readFileSync('FxcmCli.Web/wwwroot/app.js', 'utf8');
const consts = src.match(/const COMMANDS = \[[\s\S]*?\];\nconst SUB_COMMANDS = \{[\s\S]*?\};/);
if (!consts) throw new Error('constants not found');
const clsMatch = src.match(/class Discipline \{[\s\S]*?\n\}/);
if (!clsMatch) throw new Error('Discipline class not found');
const Discipline = new Function(consts[0] + clsMatch[0] + '; return Discipline;')();

let out = '', sent = [];
const fakeTerm = { write: s => { out += s; } };
const d = new Discipline(fakeTerm, line => sent.push(line));

const check = (name, cond) => console.log(name.padEnd(10), ':', cond ? 'PASS' : 'FAIL');

d.feed('a'); d.feed('b'); d.feed('c');
check('echo', out === 'abc');

out = '';
d.feed('\x7f');
check('backspace', out === '\b \b');
check('buf after bksp', d.buf === 'ab');

out = ''; sent = [];
d.feed('\r');
check('submit line', JSON.stringify(sent) === JSON.stringify(['ab\n']));
check('submit newline', out.includes('\r\n'));

out = '';
d.passwordMode = true;
d.feed('x'); d.feed('y');
check('pw mask', out === '**');
check('pw buf plain', d.buf === 'xy');

sent = [];
d.passwordMode = false;
d.submit('of all');
check('preset submit', JSON.stringify(sent) === JSON.stringify(['of all\n']));
check('hist recorded', d.hist[d.hist.length - 1] === 'ab' || d.hist.includes('ab'));

out = '';
d.hist.push('trades');
d.buf = ''; d.cursor = 0;
d.lastPrompt = '(p) fxcmcli> ';
d.feed('\x1b[A');
check('history up', out.includes('(p) fxcmcli>') && out.includes('trades') && d.buf === 'trades');

out = '';
d.feed('\x03');
check('ctrl-c clears', d.buf === '' && out.includes('^C') && out.includes('fxcmcli>'));

out = '';
d.buf = 'sta'; d.cursor = 3;
d.lastPrompt = '(p) fxcmcli> ';
d.feed('\t');
check('tab complete unique', d.buf.startsWith('status'));

console.log('ALL DISCIPLINE TESTS DONE');
