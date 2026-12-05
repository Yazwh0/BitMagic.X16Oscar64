import * as vscode from 'vscode';
import * as path from 'path';
import * as fs from 'fs';
import * as crypto from 'crypto';
import { OscarLaunchConfiguration, bitMagicConfiguration, buildProject, debugModeAssembly, isSource, outputPrg, parseJsonWithComments } from './launch';
import { Compiler } from './compiler';
import { LiveMonitor } from './live';
import { ScreenPanel } from './screen';
import { writeProject } from './template';
import { HeaderIndex } from './headerIndex';
import { registerDocs } from './docs';
import { registerHover } from './hover';

let output: vscode.OutputChannel;
let compiler: Compiler;

export function activate(context: vscode.ExtensionContext) {
    output = vscode.window.createOutputChannel('X16 Oscar64');
    compiler = new Compiler(context, output);

    // BitMagic only checks for a new X16D when it activates, and on its own it wouldn't until a debug session
    // starts, by when the old X16D is already running. So wake it up now.
    vscode.extensions.getExtension('yazwh0.bitmagic')?.activate().then(undefined, e => output.appendLine(`Couldn't start the BitMagic extension: ${e}`));

    const live = new LiveMonitor();
    const screen = new ScreenPanel(output);
    const headers = new HeaderIndex(async file => [...includeArgs(file), ...await compiler.includeFolders()]);

    context.subscriptions.push(
        output,
        compiler,
        live,
        screen,
        registerHover(headers),
        vscode.window.registerWebviewViewProvider(LiveMonitor.viewId, live),
        vscode.debug.registerDebugConfigurationProvider('oscar64', new OscarConfigurationProvider(context)),
        vscode.debug.registerDebugConfigurationProvider('oscar64', new DynamicConfigurationProvider(), vscode.DebugConfigurationProviderTriggerKind.Dynamic),
        vscode.commands.registerCommand('x16oscar64.debugFile', (uri?: vscode.Uri) => startFile(uri, false)),
        vscode.commands.registerCommand('x16oscar64.runFile', (uri?: vscode.Uri) => startFile(uri, true)),
        vscode.commands.registerCommand('x16oscar64.compileFile', (uri?: vscode.Uri) => compileFile(uri)),
        vscode.commands.registerCommand('x16oscar64.showScreen', () => screen.show()),
        vscode.commands.registerCommand('x16oscar64.createProject', createProject),
    );

    // with the X16 Reference installed, Ctrl+F1 on a register opens its entry
    registerDocs(context, headers);
}

export function deactivate() {
}

function currentFile(uri: vscode.Uri | undefined): vscode.Uri | undefined {
    return uri ?? vscode.window.activeTextEditor?.document.uri;
}

async function startFile(uri: vscode.Uri | undefined, noDebug: boolean) {
    const file = currentFile(uri);
    if (!file)
        return;

    await vscode.workspace.saveAll(false);
    await vscode.debug.startDebugging(vscode.workspace.getWorkspaceFolder(file), {
        type: 'oscar64',
        request: 'launch',
        name: `Debug ${path.basename(file.fsPath)}`,
        program: file.fsPath,
    }, { noDebug });
}

async function compileFile(uri: vscode.Uri | undefined) {
    const file = currentFile(uri);
    if (!file || !isSource(file.fsPath))
        return;

    await vscode.workspace.saveAll(false);
    const prg = outputPrg(file.fsPath);
    if (await compiler.compile(file.fsPath, prg, compilerArgs([])))
        vscode.window.setStatusBarMessage(`Oscar64: built ${path.relative(path.dirname(file.fsPath), prg)}`, 5000);
}

/** The include folders the compilerArgs setting adds (-i=include), as Oscar64 finds them: from the file's folder. */
function includeArgs(file: string): string[] {
    return compilerArgs([]).filter(a => a.startsWith('-i=')).map(a => path.resolve(path.dirname(file), a.slice(3)));
}

/** The setting's compiler arguments, then the launch configuration's. */
function compilerArgs(fromConfig: string[] | undefined): string[] {
    return [...vscode.workspace.getConfiguration('bitMagicX16Oscar64').get<string[]>('compilerArgs', []), ...(fromConfig ?? [])];
}

/** Writes a starter project into a folder the user picks, then opens it. */
async function createProject() {
    const picked = await vscode.window.showOpenDialog({ canSelectFolders: true, canSelectFiles: false, openLabel: 'Create X16 Oscar64 project here' });
    if (!picked || picked.length === 0)
        return;

    const folder = picked[0].fsPath;
    try {
        const { skipped } = writeProject(folder);
        if (skipped.length > 0)
            vscode.window.showWarningMessage(`X16 Oscar64: ${skipped.join(' and ')} ${skipped.length > 1 ? 'were' : 'was'} already there, so left as it was.`);
    } catch (e: any) {
        vscode.window.showErrorMessage(`X16 Oscar64: couldn't create the project: ${e.message}`);
        return;
    }

    await vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(folder), { forceNewWindow: !!vscode.workspace.workspaceFolders?.length });
}

/** Offers "Debug <file>" for open C files in the Run and Debug picker. */
class DynamicConfigurationProvider implements vscode.DebugConfigurationProvider {
    provideDebugConfigurations(): vscode.DebugConfiguration[] {
        return vscode.workspace.textDocuments
            .filter(d => isSource(d.fileName) && !d.isUntitled)
            .map(d => ({ type: 'oscar64', request: 'launch', name: `Debug ${path.basename(d.fileName)} on the X16`, program: d.fileName }));
    }
}

class OscarConfigurationProvider implements vscode.DebugConfigurationProvider {
    constructor(private readonly context: vscode.ExtensionContext) {
    }

    resolveDebugConfiguration(_folder: vscode.WorkspaceFolder | undefined, config: vscode.DebugConfiguration): vscode.DebugConfiguration | undefined {
        // F5 with no launch.json, from a C file: debug it
        if (!config.type && !config.request && !config.name) {
            const editor = vscode.window.activeTextEditor;
            if (!editor || !isSource(editor.document.fileName))
                return config;
            return { type: 'oscar64', request: 'launch', name: 'Debug C on the X16', program: editor.document.fileName };
        }
        return config;
    }

    async resolveDebugConfigurationWithSubstitutedVariables(folder: vscode.WorkspaceFolder | undefined, config: vscode.DebugConfiguration): Promise<vscode.DebugConfiguration | undefined> {
        const oscar = config as vscode.DebugConfiguration & OscarLaunchConfiguration;

        if (!oscar.program || !fs.existsSync(oscar.program)) {
            vscode.window.showErrorMessage(`X16 Oscar64: the program '${oscar.program ?? ''}' doesn't exist.`);
            return undefined;
        }

        const workspaceFolder = folder?.uri.fsPath ?? path.dirname(oscar.program);
        const resolve = (p: string) => path.isAbsolute(p) ? p : path.join(workspaceFolder, p);
        const program = resolve(oscar.program);

        // C is compiled first; a .prg is used as it is, with its .dbj
        let prg = program;
        if (isSource(program)) {
            prg = outputPrg(program, oscar.outputFolder ? resolve(oscar.outputFolder) : undefined);
            if (oscar.compile !== false) {
                await vscode.workspace.saveAll(false);
                if (!await compiler.compile(program, prg, compilerArgs(oscar.compilerArgs)))
                    return undefined;
            } else if (!fs.existsSync(prg)) {
                vscode.window.showErrorMessage(`X16 Oscar64: there's no '${prg}' and compile is false.`);
                return undefined;
            }
        }

        const dbj = prg.replace(/\.prg$/i, '.dbj');
        if (!fs.existsSync(dbj)) {
            vscode.window.showErrorMessage(`X16 Oscar64: there's no debug information '${path.basename(dbj)}' next to the program. Build with Oscar64's -g option.`);
            return undefined;
        }

        const assembly = debugModeAssembly(vscode.workspace.getConfiguration().get<string>('bitMagicX16Oscar64.debugModePath'), this.context.extensionPath);
        if (!fs.existsSync(assembly)) {
            vscode.window.showErrorMessage(`X16 Oscar64: the debugger isn't at '${assembly}'. Reinstall the extension, or check bitMagicX16Oscar64.debugModePath.`);
            return undefined;
        }

        let baseProject: any;
        let projectFolder: string | undefined;
        if (oscar.project) {
            const projectPath = resolve(oscar.project);
            try {
                baseProject = parseJsonWithComments(fs.readFileSync(projectPath, 'utf8'));
                projectFolder = path.dirname(projectPath);
            } catch (e: any) {
                vscode.window.showErrorMessage(`X16 Oscar64: couldn't read '${projectPath}': ${e.message}`);
                return undefined;
            }
        }

        const project = buildProject(
            {
                ...oscar,
                program,
                romFile: oscar.romFile ? resolve(oscar.romFile) : undefined,
                sourceFolder: oscar.sourceFolder ? resolve(oscar.sourceFolder) : undefined,
            },
            prg, assembly, baseProject, projectFolder);

        // the project goes in the extension's storage, named for the program so each has its own
        const storage = (this.context.storageUri ?? this.context.globalStorageUri).fsPath;
        fs.mkdirSync(storage, { recursive: true });
        const hash = crypto.createHash('sha1').update(path.resolve(program).toLowerCase()).digest('hex').slice(0, 12);
        const projectFile = path.join(storage, `${path.basename(program, path.extname(program))}-${hash}.json`);
        fs.writeFileSync(projectFile, JSON.stringify(project, null, 4));

        output.appendLine(`Debugging ${prg} (project ${projectFile})`);

        // BitMagic's adapter runs X16D, which loads the Oscar64 debug mode from the project
        return bitMagicConfiguration(config.name ?? 'Debug C on the X16', projectFile, workspaceFolder);
    }
}
