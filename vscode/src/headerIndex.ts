// The register macros and structs a C file can see: its own, and those of the headers it includes (Oscar64's from
// its include folder, yours from beside the file), followed through their includes. Files are read again only when
// they change. Also which files belong to an Oscar64 program, from the builds' .dbj.

import * as vscode from 'vscode';
import * as fs from 'fs';
import * as path from 'path';
import { HeaderDefs, includesOf, parseHeader } from './cHeaders';
import { includesCx16 } from './docLink';

interface Cached {
    mtimeMs: number;
    text: string;
}

/** How deep to follow includes. */
const maxDepth = 8;

function fileKey(file: string): string {
    const normal = path.normalize(file);
    return process.platform === 'win32' ? normal.toLowerCase() : normal;
}

export class HeaderIndex {
    private readonly files = new Map<string, Cached>();
    private readonly builds = new Map<string, { mtimeMs: number; sources: Set<string> }>();
    private workspaceBuilds: { found: number; files: Promise<string[]> } | undefined;

    /** @param includeFolders the include folders for a file: Oscar64's own, and any -i= in the compiler arguments */
    constructor(private readonly includeFolders: (file: string) => Promise<string[]>) {
    }

    /** A file's text, read again if it's changed; undefined if it can't be read. */
    private read(file: string): string | undefined {
        try {
            const mtimeMs = fs.statSync(file).mtimeMs;
            const cached = this.files.get(file);
            if (cached?.mtimeMs === mtimeMs)
                return cached.text;
            const text = fs.readFileSync(file, 'utf8');
            this.files.set(file, { mtimeMs, text });
            return text;
        } catch {
            return undefined;
        }
    }

    /** Where an include is: beside the file including it (for "..."), then the include folders. */
    private static locate(include: { file: string; system: boolean }, from: string, folders: string[]): string | undefined {
        const candidates = [...(include.system ? [] : [path.dirname(from)]), ...folders].map(f => path.join(f, include.file));
        return candidates.find(f => fs.existsSync(f));
    }

    /** The definitions a document can see, its own last so they win. */
    async definitions(document: vscode.TextDocument): Promise<HeaderDefs> {
        const folders = await this.includeFolders(document.uri.fsPath);
        const defs: HeaderDefs = { structs: new Map(), macros: new Map() };
        const seen = new Set<string>();

        const visit = (text: string, from: string, depth: number) => {
            for (const include of includesOf(text)) {
                const file = HeaderIndex.locate(include, from, folders);
                if (!file || seen.has(fileKey(file)) || depth >= maxDepth)
                    continue;
                seen.add(fileKey(file));
                const header = this.read(file);
                if (header === undefined)
                    continue;
                visit(header, file, depth + 1);
                parseHeader(header, defs);
            }
        };

        const text = document.getText();
        visit(text, document.uri.fsPath, 0);
        parseHeader(text, defs);
        return defs;
    }

    /** The workspace's .dbj files, looked for again at most every few seconds. */
    private findBuilds(): Promise<string[]> {
        if (!this.workspaceBuilds || Date.now() - this.workspaceBuilds.found > 5000) {
            const files = Promise.resolve(vscode.workspace.findFiles('**/*.dbj', '**/node_modules/**', 50))
                .then(uris => uris.map(u => u.fsPath), () => []);
            this.workspaceBuilds = { found: Date.now(), files };
        }
        return this.workspaceBuilds.files;
    }

    /** The source files a .dbj names, read again if it's changed. */
    private buildSources(dbj: string): Set<string> {
        try {
            const mtimeMs = fs.statSync(dbj).mtimeMs;
            const cached = this.builds.get(dbj);
            if (cached?.mtimeMs === mtimeMs)
                return cached.sources;
            const data = JSON.parse(fs.readFileSync(dbj, 'utf8'));
            const sources = new Set<string>();
            for (const list of [data.memory, data.functions, data.variables])
                for (const item of Array.isArray(list) ? list : []) {
                    if (typeof item?.source === 'string')
                        sources.add(fileKey(item.source));
                    for (const ref of Array.isArray(item?.references) ? item.references : [])
                        if (typeof ref?.source === 'string')
                            sources.add(fileKey(ref.source));
                }
            this.builds.set(dbj, { mtimeMs, sources });
            return sources;
        } catch {
            return new Set();
        }
    }

    /**
     * Whether a document is an Oscar64 program's: it includes a cx16 header, or a build in the workspace (or the
     * build folder beside it) used it. Other C, an STM32 project's say, never gets X16 docs.
     */
    async isOscar64(document: vscode.TextDocument): Promise<boolean> {
        if (includesCx16(document.getText()))
            return true;
        if (document.uri.scheme !== 'file')
            return false;
        const key = fileKey(document.uri.fsPath);
        const dbjs = new Set<string>();
        try {
            const beside = path.join(path.dirname(document.uri.fsPath), 'build');
            for (const f of fs.readdirSync(beside))
                if (f.toLowerCase().endsWith('.dbj'))
                    dbjs.add(path.join(beside, f));
        } catch {
            // not built there
        }
        for (const file of await this.findBuilds())
            dbjs.add(file);
        return [...dbjs].some(dbj => this.buildSources(dbj).has(key));
    }
}
