// What's under the cursor in an Oscar64 C file (vera.ctrl, MY_CTRL, 0x9f25, $ffd2 in __asm), whether a file is an
// Oscar64 program's, and the hover's text. No vscode dependency, so it can be tested on its own.

import { Resolved } from './cHeaders';

export type At =
    | { kind: 'name'; name: string; start: number; end: number }
    | { kind: 'number'; address: number; start: number; end: number };

/** Where the code on a line is: not in a string, a character literal or a // comment. */
function codeMask(text: string): boolean[] {
    const mask: boolean[] = new Array(text.length).fill(false);
    let quote: string | undefined;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (quote) {
            if (c === '\\')
                i++;
            else if (c === quote)
                quote = undefined;
        } else if (c === '"' || c === '\'') {
            quote = c;
        } else if (c === '/' && text[i + 1] === '/') {
            break;
        } else {
            mask[i] = true;
        }
    }
    return mask;
}

/**
 * What's at a character of a line: a name up to the part the cursor's on (vera, or vera.ctrl), or an address
 * written as a number (0x9f25, or $9f25 as inline assembly writes it). Undefined in strings and comments.
 */
export function at(text: string, character: number): At | undefined {
    const mask = codeMask(text);
    for (const m of text.matchAll(/(?:0x[0-9a-fA-F]+|\$[0-9a-fA-F]+)\b|[A-Za-z_]\w*(?:\s*\.\s*[A-Za-z_]\w*)*/g)) {
        const start = m.index ?? 0;
        const end = start + m[0].length;
        if (character < start || character > end)
            continue;
        if (!mask[start] || (start > 0 && /[\w$]/.test(text[start - 1])))
            return undefined;

        if (/^(0x|\$)/i.test(m[0])) {
            const address = parseInt(m[0].replace(/^(0x|\$)/i, ''), 16);
            return { kind: 'number', address, start, end };
        }

        // the parts, each with where it is
        let name = '';
        for (const part of m[0].matchAll(/[A-Za-z_]\w*/g)) {
            const partStart = start + (part.index ?? 0);
            const partEnd = partStart + part[0].length;
            name = name ? `${name}.${part[0]}` : part[0];
            if (character <= partEnd)
                return character >= partStart ? { kind: 'name', name, start: partStart, end: partEnd } : undefined;
        }
        return undefined;
    }
    return undefined;
}

/** Whether a file is for the X16 with Oscar64, from its includes: <cx16/vera.h> and the like. */
export function includesCx16(text: string): boolean {
    return /^[ \t]*#[ \t]*include[ \t]*[<"]cx16\//m.test(text);
}

/** Numbers are only taken as addresses where the X16 has something to look up: I/O and the kernal's jump table. */
export function isHardwareAddress(address: number): boolean {
    return (address >= 0x9f00 && address <= 0x9fff) || (address >= 0xfe00 && address <= 0xffff);
}

function hex(address: number): string {
    return '$' + address.toString(16).toUpperCase().padStart(4, '0');
}

/** The hover's first line, saying what a name is: a struct field, or a register macro. */
export function describe(resolved: Resolved): string {
    if (resolved.field)
        return `\`${resolved.name}\`: \`${resolved.field.name}\` in \`${resolved.field.struct}\`, at ${hex(resolved.address)}`;
    return `\`${resolved.name}\`: a register macro, for ${hex(resolved.address)}`;
}
