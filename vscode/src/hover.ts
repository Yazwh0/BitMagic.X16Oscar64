// With the X16 Reference installed, hovers on registers in an Oscar64 program: what the name is (vera.ctrl is ctrl
// in VERA, at $9F25) and the X16 Reference's entry for it, with a link to open it.

import * as vscode from 'vscode';
import { describe } from './docLink';
import { docsApi, docsExtensionId, findEntry, languages, registerAt } from './docs';
import { HeaderIndex } from './headerIndex';

export function registerHover(index: HeaderIndex): vscode.Disposable {
    return vscode.languages.registerHoverProvider(languages, {
        provideHover: (document, position) => provideHover(index, document, position),
    });
}

async function provideHover(index: HeaderIndex, document: vscode.TextDocument, position: vscode.Position): Promise<vscode.Hover | undefined> {
    const docs = docsApi();
    if (!docs || !vscode.extensions.getExtension(docsExtensionId))
        return undefined;
    const found = await registerAt(index, document, position);
    if (!found)
        return undefined;

    const key = process.platform === 'darwin' ? 'Cmd+F1' : 'Ctrl+F1';
    const md = new vscode.MarkdownString();
    if (found.resolved)
        md.appendMarkdown(describe(found.resolved) + '\n\n');
    try {
        const entry = await findEntry(docs, found);
        if (entry)
            md.appendMarkdown(docs.hoverMarkdown(entry) + ` (${key})`);
        else if (!await docs.ready(false))
            md.appendMarkdown(`[Open in the X16 Reference](${docs.showLink({ address: found.address })}) (${key})`);
        else if (!found.resolved)
            return undefined; // a number the reference has nothing for
    } catch {
        // the reference had a problem: just what the name is, then
    }
    md.isTrusted = { enabledCommands: ['x16docs.show'] };

    const line = position.line;
    return new vscode.Hover(md, new vscode.Range(line, found.start, line, found.end));
}
