// Finds Oscar64 (the setting, the PATH, or a copy the extension downloaded) and compiles with it, putting its
// messages in the Problems view.
import * as vscode from 'vscode';
import * as cp from 'child_process';
import * as fs from 'fs';
import * as https from 'https';
import * as path from 'path';
import { CompilerMessage, compilerArguments, parseCompilerOutput } from './launch';

/** The Oscar64 release the extension downloads when there isn't one. */
export const oscar64Version = 'v1.32.273';

export class Compiler implements vscode.Disposable {
    private readonly diagnostics = vscode.languages.createDiagnosticCollection('oscar64');

    constructor(private readonly context: vscode.ExtensionContext, private readonly output: vscode.OutputChannel) {
    }

    /**
     * Compiles a C file to a .prg (with its .dbj). Returns false, having shown why, if it failed or there's no
     * compiler.
     */
    async compile(source: string, prg: string, extra: string[]): Promise<boolean> {
        const exe = await this.find();
        if (!exe)
            return false;

        fs.mkdirSync(path.dirname(prg), { recursive: true });
        const args = compilerArguments(source, prg, extra);
        this.output.appendLine(`> ${exe} ${args.join(' ')}`);

        const result = await vscode.window.withProgress(
            { location: vscode.ProgressLocation.Window, title: `Oscar64: compiling ${path.basename(source)}` },
            () => run(exe, args, path.dirname(source)));

        if (result.output.trim().length > 0)
            this.output.appendLine(result.output.trimEnd());
        this.show(parseCompilerOutput(result.output));

        if (result.error) {
            vscode.window.showErrorMessage(`Oscar64 couldn't be run: ${result.error}`);
            return false;
        }
        if (result.code !== 0) {
            const choice = await vscode.window.showErrorMessage(`Oscar64 found errors in ${path.basename(source)}.`, 'Show Problems', 'Show Output');
            if (choice === 'Show Problems')
                vscode.commands.executeCommand('workbench.actions.view.problems');
            else if (choice === 'Show Output')
                this.output.show();
            return false;
        }
        if (!fs.existsSync(prg) || !fs.existsSync(prg.replace(/\.prg$/i, '.dbj'))) {
            vscode.window.showErrorMessage(`Oscar64 didn't write ${path.basename(prg)} and its .dbj.`);
            return false;
        }
        return true;
    }

    private show(messages: CompilerMessage[]) {
        this.diagnostics.clear();
        const byFile = new Map<string, vscode.Diagnostic[]>();
        for (const m of messages) {
            const position = new vscode.Position(Math.max(0, m.line - 1), Math.max(0, m.column - 1));
            const d = new vscode.Diagnostic(new vscode.Range(position, position), m.message,
                m.severity === 'error' ? vscode.DiagnosticSeverity.Error : vscode.DiagnosticSeverity.Warning);
            d.source = 'oscar64';
            d.code = m.code;
            const file = path.normalize(m.file);
            byFile.set(file, [...(byFile.get(file) ?? []), d]);
        }
        for (const [file, list] of byFile)
            this.diagnostics.set(vscode.Uri.file(file), list);
    }

    /** The compiler: the setting, then oscar64 on the PATH, then a downloaded copy (offering to download one). */
    async find(): Promise<string | undefined> {
        const setting = vscode.workspace.getConfiguration('bitMagicX16Oscar64').get<string>('compilerPath', '').trim();
        if (setting) {
            const exe = fs.existsSync(setting) && fs.statSync(setting).isDirectory()
                ? [path.join(setting, 'oscar64.exe'), path.join(setting, 'bin', 'oscar64.exe'), path.join(setting, 'oscar64')].find(f => fs.existsSync(f))
                : setting;
            if (exe && fs.existsSync(exe))
                return exe;
            vscode.window.showErrorMessage(`Oscar64 isn't at '${setting}' (bitMagicX16Oscar64.compilerPath).`);
            return undefined;
        }

        const onPath = await which(process.platform === 'win32' ? 'oscar64.exe' : 'oscar64');
        if (onPath)
            return onPath;

        const downloaded = this.downloadedPath();
        if (fs.existsSync(downloaded))
            return downloaded;

        if (process.platform !== 'win32') {
            vscode.window.showErrorMessage('Oscar64 isn\'t on the PATH. Build it from https://github.com/drmortalwombat/oscar64 and set bitMagicX16Oscar64.compilerPath.');
            return undefined;
        }

        const choice = await vscode.window.showInformationMessage(
            `Oscar64 isn't installed (or on the PATH). Download Oscar64 ${oscar64Version} from its GitHub releases?`, 'Download', 'Set Path');
        if (choice === 'Set Path') {
            vscode.commands.executeCommand('workbench.action.openSettings', 'bitMagicX16Oscar64.compilerPath');
            return undefined;
        }
        if (choice !== 'Download')
            return undefined;

        try {
            await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: `Downloading Oscar64 ${oscar64Version}` }, () => this.download());
            return downloaded;
        } catch (e: any) {
            vscode.window.showErrorMessage(`Couldn't download Oscar64: ${e.message ?? e}`);
            return undefined;
        }
    }

    private includes: { found: number; folders: Promise<string[]> } | undefined;

    /**
     * Oscar64's include folders, for reading its headers: next to the compiler (bin/../include, as its releases
     * have it). Found without a word, and kept for half a minute; empty if there's no compiler.
     */
    includeFolders(): Promise<string[]> {
        if (!this.includes || Date.now() - this.includes.found > 30000)
            this.includes = { found: Date.now(), folders: this.findIncludeFolders() };
        return this.includes.folders;
    }

    private async findIncludeFolders(): Promise<string[]> {
        let exe: string | undefined;
        const setting = vscode.workspace.getConfiguration('bitMagicX16Oscar64').get<string>('compilerPath', '').trim();
        if (setting) {
            exe = fs.existsSync(setting) && fs.statSync(setting).isDirectory()
                ? [path.join(setting, 'oscar64.exe'), path.join(setting, 'bin', 'oscar64.exe'), path.join(setting, 'oscar64')].find(f => fs.existsSync(f))
                : setting;
        } else {
            exe = await which(process.platform === 'win32' ? 'oscar64.exe' : 'oscar64');
            if (!exe && fs.existsSync(this.downloadedPath()))
                exe = this.downloadedPath();
        }
        if (!exe)
            return [];
        const bin = path.dirname(exe);
        return [path.join(bin, '..', 'include'), path.join(bin, 'include')].filter(f => fs.existsSync(f));
    }

    private downloadFolder(): string {
        return path.join(this.context.globalStorageUri.fsPath, 'oscar64', oscar64Version);
    }

    private downloadedPath(): string {
        return path.join(this.downloadFolder(), 'oscar64', 'bin', 'oscar64.exe');
    }

    private async download() {
        const folder = this.downloadFolder();
        fs.mkdirSync(folder, { recursive: true });
        const zip = path.join(folder, 'oscar64.zip');
        await fetch(`https://github.com/drmortalwombat/oscar64/releases/download/${oscar64Version}/oscar64.zip`, zip);

        // Windows has tar for zips (bsdtar) since Windows 10
        const result = await run('tar', ['-xf', zip, '-C', folder], folder);
        fs.rmSync(zip, { force: true });
        if (result.code !== 0 || !fs.existsSync(this.downloadedPath()))
            throw new Error(`unpacking failed: ${result.error ?? result.output}`);
        this.output.appendLine(`Downloaded Oscar64 ${oscar64Version} to ${folder}`);
    }

    dispose() {
        this.diagnostics.dispose();
    }
}

interface RunResult { code: number | null; output: string; error?: string; }

function run(exe: string, args: string[], cwd: string): Promise<RunResult> {
    return new Promise(resolve => {
        cp.execFile(exe, args, { cwd, windowsHide: true, maxBuffer: 16 * 1024 * 1024 }, (error, stdout, stderr) => {
            const output = `${stdout ?? ''}${stderr ?? ''}`;
            const code = error ? (typeof (error as any).code === 'number' ? (error as any).code : null) : 0;
            resolve({ code, output, error: code === null && error ? error.message : undefined });
        });
    });
}

function which(name: string): Promise<string | undefined> {
    return new Promise(resolve => {
        cp.execFile(process.platform === 'win32' ? 'where' : 'which', [name], { windowsHide: true }, (error, stdout) => {
            const first = error ? undefined : stdout.split(/\r?\n/).find(l => l.trim());
            resolve(first?.trim());
        });
    });
}

/** Downloads a URL to a file, following redirects (GitHub's release downloads redirect). */
function fetch(url: string, file: string, redirects = 5): Promise<void> {
    return new Promise((resolve, reject) => {
        https.get(url, { headers: { 'User-Agent': 'bitmagic-x16oscar64' } }, response => {
            const status = response.statusCode ?? 0;
            if (status >= 300 && status < 400 && response.headers.location && redirects > 0) {
                response.resume();
                fetch(new URL(response.headers.location, url).toString(), file, redirects - 1).then(resolve, reject);
                return;
            }
            if (status !== 200) {
                response.resume();
                reject(new Error(`HTTP ${status}`));
                return;
            }
            const stream = fs.createWriteStream(file);
            response.pipe(stream);
            stream.on('finish', () => stream.close(() => resolve()));
            stream.on('error', reject);
        }).on('error', reject);
    });
}
