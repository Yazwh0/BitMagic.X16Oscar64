// The X16's registers as C headers name them, for hovers and the X16 Reference's Ctrl+F1: register macros
// (#define vera (*(VERA *)0x9f20), #define MY_CTRL (*(volatile char *)0x9f25)) and the structs they point at, so
// vera.ctrl is $9F25. Only these two patterns are read, not C in general. No vscode dependency, so it can be tested
// on its own.

export interface StructField {
    name: string;
    offset: number;
    /** The field's type name, for a struct inside a struct. */
    type: string;
}

export interface StructDef {
    name: string;
    fields: StructField[];
    size: number;
}

export interface RegisterMacro {
    name: string;
    /** The type it points at: a struct's name, or a plain type like char. */
    type: string;
    address: number;
}

export interface HeaderDefs {
    structs: Map<string, StructDef>;
    macros: Map<string, RegisterMacro>;
}

/** Oscar64's sizes: int is 16 bits, as on the 6502. */
const sizes: Record<string, number> = {
    char: 1, byte: 1, sbyte: 1, bool: 1, int8_t: 1, uint8_t: 1,
    int: 2, short: 2, word: 2, sword: 2, int16_t: 2, uint16_t: 2, unsigned: 2, signed: 2,
    long: 4, dword: 4, sdword: 4, int32_t: 4, uint32_t: 4, float: 4,
};

const qualifiers = new Set(['volatile', 'const', 'unsigned', 'signed', 'struct', 'register', 'static', '__striped']);

/** Text with its comments blanked out, keeping the lines where they were. */
export function stripComments(text: string): string {
    return text.replace(/\/\*[\s\S]*?\*\/|\/\/[^\n]*/g, m => m.replace(/[^\n]/g, ' '));
}

/** A type's name from its words (volatile unsigned char gives char, struct VERA gives VERA). */
function typeName(words: string): string | undefined {
    const parts = words.trim().split(/\s+/).filter(w => w && !qualifiers.has(w));
    if (parts.length)
        return parts[parts.length - 1];
    // unsigned or signed on its own is an int
    return /\b(unsigned|signed)\b/.test(words) ? 'int' : undefined;
}

function sizeOf(type: string, structs: Map<string, StructDef>): number | undefined {
    return sizes[type] ?? structs.get(type)?.size;
}

/** A number as C (0x9f25, 40741) or the 6502 ($9f25) writes it. */
export function parseNumber(text: string): number | undefined {
    const t = text.trim();
    if (/^0x[0-9a-f]+$/i.test(t))
        return parseInt(t.slice(2), 16);
    if (/^\$[0-9a-f]+$/i.test(t))
        return parseInt(t.slice(1), 16);
    if (/^\d+$/.test(t))
        return parseInt(t, 10);
    return undefined;
}

/**
 * A struct's fields and their offsets. Fields after one whose size isn't known (a type it can't work out) are left
 * out, as their offsets would be wrong.
 */
function parseFields(name: string, body: string, structs: Map<string, StructDef>): StructDef {
    const fields: StructField[] = [];
    let offset = 0;
    let known = true;
    for (const declaration of body.split(';')) {
        const d = declaration.trim();
        if (!d || !known)
            continue;
        // the type, then one or more declarators: name, *name, name[4]
        const declarator = String.raw`\**\s*[A-Za-z_]\w*\s*(?:\[\s*\w+\s*\])?`;
        const m = new RegExp(String.raw`^((?:[A-Za-z_]\w*\s+)*?[A-Za-z_]\w*)\s*(${declarator}(?:\s*,\s*${declarator})*)\s*$`).exec(d);
        const type = m ? typeName(m[1]) : undefined;
        if (!m || !type) {
            known = false;
            continue;
        }
        for (const declarator of m[2].split(',')) {
            const dm = /^\s*(\**)\s*([A-Za-z_]\w*)\s*(?:\[\s*(\w+)\s*\])?\s*$/.exec(declarator);
            if (!dm)
                continue;
            const size = dm[1] ? 2 : sizeOf(type, structs);
            const count = dm[3] === undefined ? 1 : parseNumber(dm[3]);
            if (size === undefined || count === undefined) {
                known = false;
                break;
            }
            fields.push({ name: dm[2], offset, type: dm[1] ? 'pointer' : type });
            offset += size * count;
        }
    }
    return { name, fields, size: known ? offset : NaN };
}

/** The register macros and structs a header (or source file) defines. */
export function parseHeader(text: string, into: HeaderDefs = { structs: new Map(), macros: new Map() }): HeaderDefs {
    const code = stripComments(text);

    // struct NAME { ... };  or  typedef struct [NAME] { ... } ALIAS;
    for (const m of code.matchAll(/\b(typedef\s+)?struct\s+([A-Za-z_]\w*)?\s*\{([^{}]*)\}\s*([A-Za-z_]\w*)?\s*;/g)) {
        const name = m[2] ?? m[4];
        if (!name)
            continue;
        const def = parseFields(name, m[3], into.structs);
        into.structs.set(name, def);
        if (m[1] && m[4] && m[4] !== name)
            into.structs.set(m[4], { ...def, name: m[4] });
    }

    // #define NAME (*(TYPE *)ADDRESS)
    for (const m of code.matchAll(/^[ \t]*#[ \t]*define[ \t]+([A-Za-z_]\w*)[ \t]+\([ \t]*\*[ \t]*\(([^()*]+)\*[ \t]*\)[ \t]*(0x[0-9a-fA-F]+|\d+)[ \t]*\)/gm)) {
        const type = typeName(m[2]);
        const address = parseNumber(m[3]);
        if (type && address !== undefined)
            into.macros.set(m[1], { name: m[1], type, address });
    }
    return into;
}

/** The files a source includes: <cx16/vera.h> from the include folders, "hw.h" from beside it first. */
export function includesOf(text: string): { file: string; system: boolean }[] {
    const found: { file: string; system: boolean }[] = [];
    for (const m of stripComments(text).matchAll(/^[ \t]*#[ \t]*include[ \t]*([<"])([^>"]+)[>"]/gm))
        found.push({ file: m[2].trim(), system: m[1] === '<' });
    return found;
}

export interface Resolved {
    /** As written: vera.ctrl. */
    name: string;
    address: number;
    /** A struct field: the struct and the field. */
    field?: { struct: string; name: string };
    /** The macro it starts from. */
    macro: string;
}

/** What a name like vera.ctrl or MY_CTRL is: a register macro, then struct fields from it. */
export function resolve(name: string, defs: HeaderDefs): Resolved | undefined {
    const [first, ...rest] = name.split('.');
    const macro = defs.macros.get(first);
    if (!macro)
        return undefined;
    let address = macro.address;
    let type = macro.type;
    let field: Resolved['field'];
    for (const part of rest) {
        const struct = defs.structs.get(type);
        const f = struct?.fields.find(x => x.name === part);
        if (!struct || !f)
            return undefined;
        address += f.offset;
        type = f.type;
        field = { struct: struct.name, name: f.name };
    }
    return { name, address, field, macro: macro.name };
}
