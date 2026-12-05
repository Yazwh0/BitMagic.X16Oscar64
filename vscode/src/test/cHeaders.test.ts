import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import { includesOf, parseHeader, parseNumber, resolve, stripComments } from '../cHeaders';

// as Oscar64 1.32's c64/types.h and cx16/vera.h have them, cut down
const types = 'typedef unsigned char\tbyte;\ntypedef unsigned int\tword;\n';
const vera = `
#include <c64/types.h>

#define VERA_CTRL_RESET\t\t0x80

struct VERA
{
\tvolatile word\taddr;
\tvolatile byte\taddrh;
\tvolatile byte\tdata0, data1;

\tvolatile byte\tctrl;          // $9F25
\tvolatile byte\tien;
\tvolatile byte\tisr;
\tvolatile byte\tirqline;

\tvolatile byte\tdcvideo;
\tvolatile byte\tdchscale;
\tvolatile byte\tdcvscale;
\tvolatile byte\tdcborder;

\tvolatile byte\tl0config;
\tvolatile byte\tl0mapbase;
\tvolatile byte\tl0tilebase;
\tvolatile word\tl0hscroll;
\tvolatile word\tl0vscroll;
};

#define vera    (*(VERA *)0x9f20)
`;

function defs() {
    return parseHeader(vera, parseHeader(types));
}

test('a struct\'s fields, with bytes and words', () => {
    const struct = defs().structs.get('VERA')!;
    assert.deepEqual(struct.fields.map(f => [f.name, f.offset]), [
        ['addr', 0], ['addrh', 2], ['data0', 3], ['data1', 4], ['ctrl', 5], ['ien', 6], ['isr', 7], ['irqline', 8],
        ['dcvideo', 9], ['dchscale', 10], ['dcvscale', 11], ['dcborder', 12],
        ['l0config', 13], ['l0mapbase', 14], ['l0tilebase', 15], ['l0hscroll', 16], ['l0vscroll', 18],
    ]);
    assert.equal(struct.size, 20);
});

test('vera.ctrl is the struct macro\'s address plus the field\'s offset', () => {
    assert.deepEqual(resolve('vera.ctrl', defs()), { name: 'vera.ctrl', address: 0x9f25, field: { struct: 'VERA', name: 'ctrl' }, macro: 'vera' });
    assert.equal(resolve('vera.dcborder', defs())?.address, 0x9f2c);
    assert.equal(resolve('vera.l0vscroll', defs())?.address, 0x9f32);
    assert.equal(resolve('vera', defs())?.address, 0x9f20);
});

test('names that aren\'t registers', () => {
    assert.equal(resolve('vera.nothing', defs()), undefined);
    assert.equal(resolve('VERA_CTRL_RESET', defs()), undefined);
    assert.equal(resolve('printf', defs()), undefined);
});

test('your own register macros', () => {
    const own = parseHeader([
        '#define MY_CTRL (*(volatile char *)0x9f25)',
        '#  define BORDER  ( * ( volatile unsigned char * ) 40748 )',
        '#define SCREEN ((char *)0x0400)',    // a pointer, not a register
    ].join('\n'));
    assert.equal(resolve('MY_CTRL', own)?.address, 0x9f25);
    assert.equal(resolve('BORDER', own)?.address, 0x9f2c);
    assert.equal(resolve('SCREEN', own), undefined);
});

test('typedef structs, arrays, pointers and nested structs', () => {
    const d = parseHeader(`
        typedef struct { char x, y; } Point;
        struct Thing { int a; char b[3]; char *p; Point at; unsigned flags; };
        #define THING (*(struct Thing *)0x9f40)
    `);
    assert.deepEqual(d.structs.get('Thing')!.fields.map(f => [f.name, f.offset]), [['a', 0], ['b', 2], ['p', 5], ['at', 7], ['flags', 9]]);
    assert.equal(resolve('THING.at.y', d)?.address, 0x9f40 + 8);
});

test('fields after a type it doesn\'t know are left out, as their offsets would be wrong', () => {
    const d = parseHeader('struct S { char a; Mystery m; char b; };');
    assert.deepEqual(d.structs.get('S')!.fields.map(f => f.name), ['a']);
});

test('comments don\'t count', () => {
    assert.equal(parseHeader('// #define X (*(char *)0x9f25)\n/* #define Y (*(char *)0x9f26) */').macros.size, 0);
    assert.equal(stripComments('a /* b\nc */ d').split('\n').length, 2);
});

test('includes, from the include folders or beside the file', () => {
    assert.deepEqual(includesOf('#include <cx16/vera.h>\n# include "hw.h"\n// #include "not.h"'),
        [{ file: 'cx16/vera.h', system: true }, { file: 'hw.h', system: false }]);
});

test('numbers as C and the 6502 write them', () => {
    assert.equal(parseNumber('0x9F25'), 0x9f25);
    assert.equal(parseNumber('$ffd2'), 0xffd2);
    assert.equal(parseNumber('40741'), 40741);
    assert.equal(parseNumber('VERA'), undefined);
});
