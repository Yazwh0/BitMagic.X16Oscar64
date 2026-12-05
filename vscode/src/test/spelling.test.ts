import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { cspellJson, oscar64Words, wordList, wordListPath, wordsOf } from '../spelling';
import { writeProject } from '../template';

test('the words the spell checker would flag are there', () => {
    for (const w of ['dcborder', 'dcvideo', 'mapbase', 'tilebase', 'hscroll', 'audioctrl', 'spictrl', 'irqline', 'addrh',
        'striped', 'hwinterrupt', 'noinline', 'forceinline', 'zeropage', 'dynstack', 'bankof', 'memmap',
        'charmap', 'callinline', 'bytecode', 'vsprmode', 'vsprszize', 'nchroma', 'aflow', 'sprcol', 'addrsel', 'dcsel',
        'getn', 'putw', 'fliph', 'vram', 'krnio', 'conio', 'petscii', 'sregs', 'tmpy'])
        assert.ok(oscar64Words.includes(w), w);
});

test('every field of the VERA struct is covered', () => {
    // as cx16/vera.h has them
    const fields = ['addr', 'addrh', 'data0', 'data1', 'ctrl', 'ien', 'isr', 'irqline', 'dcvideo', 'dchscale', 'dcvscale', 'dcborder',
        'l0config', 'l0mapbase', 'l0tilebase', 'l0hscroll', 'l0vscroll', 'l1config', 'l1mapbase', 'l1tilebase', 'l1hscroll', 'l1vscroll',
        'audioctrl', 'audiorate', 'audiodata', 'spidata', 'spictrl'];
    const words = new Set(oscar64Words);
    assert.deepEqual(fields.flatMap(wordsOf).filter(w => !words.has(w)), []);
});

test('names are split as cspell splits them', () => {
    assert.deepEqual(wordsOf('VERASpriteMode'), ['vera', 'sprite', 'mode']);
    assert.deepEqual(wordsOf('l0hscroll'), ['hscroll']);
    assert.deepEqual(wordsOf('VERA_DCVIDEO_NCHROMA'), ['vera', 'dcvideo', 'nchroma']);
    assert.deepEqual(wordsOf('__striped'), ['striped']);
    assert.deepEqual(wordsOf('__sp'), []);
});

test('the words are what cspell can match: letters, sorted, no repeats', () => {
    for (const w of oscar64Words)
        assert.match(w, /^[a-z]{3,}$/, w);
    assert.deepEqual([...oscar64Words], [...new Set(oscar64Words)].sort());
});

test('a new project gets the cspell files, and cspell.json uses the word list', () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'x16oscar64-spelling-'));
    writeProject(folder);

    const config = JSON.parse(fs.readFileSync(path.join(folder, 'cspell.json'), 'utf8'));
    assert.deepEqual(config, JSON.parse(cspellJson));
    assert.deepEqual(config.dictionaries, ['oscar64']);
    assert.equal(path.normalize(path.join(folder, config.dictionaryDefinitions[0].path)), path.normalize(path.join(folder, wordListPath)));

    const text = fs.readFileSync(path.join(folder, wordListPath), 'utf8');
    assert.equal(text, wordList);
    assert.deepEqual(text.split('\n').filter(l => l && !l.startsWith('#')), [...oscar64Words]);
});
