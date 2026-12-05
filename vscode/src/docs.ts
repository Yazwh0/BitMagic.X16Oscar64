// The X16 Reference (the BitMagic X16 Documentation extension), if it's installed: Ctrl+F1 on a register in an
// Oscar64 program (vera.ctrl, your own register macro, 0x9f25, $ffd2 in __asm) opens its entry, and hovers show it.
// Without it, nothing here does anything.

import * as vscode from 'vscode';
import { Resolved, resolve } from './cHeaders';
import { at, isHardwareAddress } from './docLink';
import { HeaderIndex } from './headerIndex';

export const docsExtensionId = 'yazwh0.bitmagic-x16documentation';

/** What the X16 Reference knows about something. */
export interface DocEntry {
    name: string;
    address?: number;
    addressEnd?: number;
    target: { book: string; chapter: string; anchor?: string };
}

/** The parts of the X16 Reference's API used here. */
export interface DocsApi {
    ready(download?: boolean): Promise<boolean>;
    addressName(address: number): Promise<DocEntry | undefined>;
    hoverMarkdown(entry: DocEntry, options?: { brief?: boolean }): string;
    showLink(target: { address: number } | DocEntry['target']): string;
    registerLookupProvider?(languageId: string,
        provider: (document: vscode.TextDocument, position: vscode.Position) => Thenable<{ address: number } | DocEntry['target'] | undefined>): vscode.Disposable;
}

/** Oscar64 compiles C and C++. */
export const languages = ['c', 'cpp'];

let api: DocsApi | undefined;
const providers: vscode.Disposable[] = [];

/** The X16 Reference's API, once it's been found; undefined if it isn't installed. */
export function docsApi(): DocsApi | undefined {
    return api;
}

export interface Found {
    address: number;
    /** What a name resolved to; undefined for an address written as a number. */
    resolved?: Resolved;
    start: number;
    end: number;
}

/** The register at a position in an Oscar64 file: a name the headers define, or a number that's an X16 address. */
export async function registerAt(index: HeaderIndex, document: vscode.TextDocument, position: vscode.Position): Promise<Found | undefined> {
    const found = at(document.lineAt(position.line).text, position.character);
    if (!found || !await index.isOscar64(document))
        return undefined;
    if (found.kind === 'number')
        return isHardwareAddress(found.address) ? { address: found.address, start: found.start, end: found.end } : undefined;
    const resolved = resolve(found.name, await index.definitions(document));
    return resolved ? { address: resolved.address, resolved, start: found.start, end: found.end } : undefined;
}

/**
 * The X16 Reference's entry for an address, if its docs are downloaded and have one. A number has to be the entry's
 * own address, not just inside a range, or every number in RAM would have a hover. Never starts a download.
 */
export async function findEntry(docs: DocsApi, found: Found): Promise<DocEntry | undefined> {
    if (!await docs.ready(false))
        return undefined;
    const entry = await docs.addressName(found.address);
    if (entry && !found.resolved && entry.address !== found.address)
        return undefined;
    return entry;
}

/** Looks for the X16 Reference now and whenever extensions change, and registers the Ctrl+F1 provider with it. */
export function registerDocs(context: vscode.ExtensionContext, index: HeaderIndex) {
    const connect = async () => {
        const ext = vscode.extensions.getExtension<DocsApi>(docsExtensionId);
        if (!ext) {
            api = undefined;
            providers.splice(0).forEach(p => p.dispose());
            return;
        }
        if (api)
            return;
        try {
            const docs = await ext.activate();
            api = docs;
            for (const language of languages) {
                const provider = docs?.registerLookupProvider?.(language, async (document, position) => {
                    const found = await registerAt(index, document, position);
                    if (!found)
                        return undefined;
                    // with the docs downloaded, the entry the hover shows; without, the reference finds it once it's
                    // downloaded them
                    if (await docs.ready(false))
                        return (await findEntry(docs, found))?.target;
                    return { address: found.address };
                });
                if (provider)
                    providers.push(provider);
            }
        } catch {
            api = undefined; // it failed to start: carry on without it
        }
    };

    context.subscriptions.push(
        vscode.extensions.onDidChange(connect),
        { dispose: () => providers.splice(0).forEach(p => p.dispose()) },
    );
    connect();
}
