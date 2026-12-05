import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import { at, describe, includesCx16, isHardwareAddress } from '../docLink';

test('the name under the cursor, up to the part it\'s on', () => {
    const line = '    vera.ctrl = 0;';
    assert.deepEqual(at(line, 10), { kind: 'name', name: 'vera.ctrl', start: 9, end: 13 });
    assert.deepEqual(at(line, 5), { kind: 'name', name: 'vera', start: 4, end: 8 });
    assert.equal(at(line, 1), undefined);
});

test('spaces around the dot', () => {
    assert.deepEqual(at('vera . ctrl = 0;', 9), { kind: 'name', name: 'vera.ctrl', start: 7, end: 11 });
});

test('addresses written as numbers, in C and in __asm', () => {
    assert.deepEqual(at('*(char *)0x9f25 = 1;', 12), { kind: 'number', address: 0x9f25, start: 9, end: 15 });
    assert.deepEqual(at('    jsr $ffd2', 9), { kind: 'number', address: 0xffd2, start: 8, end: 13 });
});

test('not in comments or strings', () => {
    assert.equal(at('x = 1; // vera.ctrl', 14), undefined);
    assert.equal(at('printf("vera.ctrl");', 10), undefined);
});

test('an Oscar64 X16 program includes a cx16 header', () => {
    assert.ok(includesCx16('#include <stdio.h>\n#include <cx16/vera.h>\n'));
    assert.ok(includesCx16('#include "cx16/vera.h"'));
    assert.ok(!includesCx16('#include <stdio.h>\n// #include <cx16/vera.h>'));
    assert.ok(!includesCx16('#include "stm32f4xx.h"'));
});

test('only I/O and kernal addresses are looked up as numbers', () => {
    assert.ok(isHardwareAddress(0x9f25));
    assert.ok(isHardwareAddress(0xffd2));
    assert.ok(!isHardwareAddress(0x0400));
    assert.ok(!isHardwareAddress(0x10));
});

test('the hover says what the name is', () => {
    assert.equal(describe({ name: 'vera.ctrl', address: 0x9f25, field: { struct: 'VERA', name: 'ctrl' }, macro: 'vera' }),
        '`vera.ctrl`: `ctrl` in `VERA`, at $9F25');
    assert.equal(describe({ name: 'MY_CTRL', address: 0x9f25, macro: 'MY_CTRL' }), '`MY_CTRL`: a register macro, for $9F25');
});
