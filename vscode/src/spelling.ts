// Oscar64's and the X16's words for a spell checker, so Code Spell Checker (cspell) doesn't flag dcborder,
// __striped, VSPRMODE and the rest. New projects get them in .vscode/oscar64-words.txt, used by their cspell.json.
// No vscode dependency.
//
// The words are checked against Oscar64 1.32: its own keywords (from the compiler) and #pragma names, and the names
// in cx16/vera.h and vera.c. cspell splits names at underscores, digits and changes of case (VERASpriteMode,
// l0hscroll, VERA_DCVIDEO_NCHROMA), so the list is of the parts.

/** Oscar64's keywords (__striped, __interrupt) and the registers inline assembly can name (__accu, __sp). */
const keywords = [
    '__asm', '__assume', '__bankof', '__dynstack', '__export', '__fastcall', '__forceinline', '__hwinterrupt', '__interrupt',
    '__memmap', '__native', '__noinline', '__preserves', '__striped', '__zeropage',
    '__accu', '__addr', '__fp', '__ip', '__regs', '__sp', '__sregs', '__tmp', '__tmpy',
];

/** The #pragma names. */
const pragmas = [
    'align', 'bss', 'bytecode', 'callinline', 'charmap', 'code', 'compile', 'data', 'intrinsic', 'native', 'once',
    'optimize', 'region', 'runtime', 'section', 'startup', 'unroll', 'stacksize', 'heapsize',
];

/** cx16/vera.h and vera.c: the VERA struct's fields, its constants, and the VRAM, palette and sprite functions. */
const vera = [
    'vera', 'addr', 'addrh', 'data0', 'data1', 'ctrl', 'ien', 'isr', 'irqline', 'dcvideo', 'dchscale', 'dcvscale', 'dcborder',
    'l0config', 'l0mapbase', 'l0tilebase', 'l0hscroll', 'l0vscroll', 'l1config', 'l1mapbase', 'l1tilebase', 'l1hscroll', 'l1vscroll',
    'audioctrl', 'audiorate', 'audiodata', 'spidata', 'spictrl',
    'VERA_ADDRH_DECR', 'VERA_ADDRH_INC', 'VERA_CTRL_RESET', 'VERA_CTRL_DCSEL', 'VERA_CTRL_ADDRSEL',
    'VERA_IRQ_AFLOW', 'VERA_IRQ_SPRCOL', 'VERA_IRQ_VSYNC',
    'VERA_DCVIDEO_MODE_NTSC', 'VERA_DCVIDEO_MODE_RGBI', 'VERA_DCVIDEO_MODE_VGA', 'VERA_DCVIDEO_NCHROMA',
    'VERA_LAYER_BITMAP', 'VERA_LAYER_T256C', 'VSPRMODE', 'VSPRSZIZE', 'VSPRPRI', 'VERASpriteMode',
    'vram_addr', 'vram_fill', 'vram_getn', 'vram_getw', 'vram_putn', 'vram_putw',
    'vera_pal_getn', 'vera_pal_putn', 'vera_spr_set', 'vera_spr_flip', 'fliph', 'flipv',
];

/** Oscar64's other libraries an X16 program uses, and the names around it. */
const library = ['oscar', 'oscar64', 'conio', 'kernalio', 'krnio', 'petscii', 'iocharmap', 'kernal', 'cx16'];

/** The names, as Oscar64 and its headers write them. */
export const oscar64Names: readonly string[] = [...keywords, ...pragmas, ...vera, ...library];

/** The words cspell sees in a name: split at underscores, digits and changes of case, of 3 letters or more. */
export function wordsOf(name: string): string[] {
    return name
        .replace(/([a-z])([A-Z])/g, '$1 $2')          // VERASprite|Mode
        .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')    // VERA|Sprite
        .split(/[\s_0-9]+/)
        .filter(w => w.length >= 3)
        .map(w => w.toLowerCase());
}

export const oscar64Words: readonly string[] = [...new Set(oscar64Names.flatMap(wordsOf))].sort();

/** Where the word list goes in a project. */
export const wordListPath = '.vscode/oscar64-words.txt';

/** The word list file: a comment, then one word a line, as cspell reads it. */
export const wordList = [
    '# Oscar64\'s and the X16\'s words, so the spell checker doesn\'t flag them. Add your own words below.',
    ...oscar64Words,
].join('\n') + '\n';

/**
 * The project's cspell.json: the words as a dictionary for every file (so README and the like are covered too), and
 * the one the "add word" quick fix writes to.
 */
export const cspellJson = JSON.stringify({
    version: '0.2',
    dictionaryDefinitions: [
        { name: 'oscar64', path: `./${wordListPath}`, addWords: true },
    ],
    dictionaries: ['oscar64'],
}, null, 4) + '\n';
