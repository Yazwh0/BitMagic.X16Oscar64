import * as vscode from 'vscode';
import * as path from 'path';
import * as fs from 'fs';
import * as crypto from 'crypto';
import { BuiltProgram, OscarLaunchConfiguration, bitMagicConfiguration, buildProject, debugModeAssembly, isSource, outputPrg } from './launch';
import { ProjectFile, SettingDefaults, findProjectFile, hasPrograms, includeFolders, projectFileName, readProjectFile, resolveConfiguration } from './projectFile';
import { registerProjectEditor } from './projectEditor/projectEditor';
import { Compiler } from './compiler';
import { LiveMonitor } from './live';
import { ScreenPanel } from './screen';
import { projectFile, writeProject } from './template';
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
        registerProjectEditor(context, {
            viewType: 'x16oscar64.projectEditor',
            fileName: projectFileName,
            schema: 'oscar64Project.schema.json',
            title: 'Oscar64 Project Settings',
            openSettingsCommand: 'x16oscar64.openProjectSettings',
            openJsonCommand: 'x16oscar64.openProjectJson',
            createProject: createProjectFile,
        }),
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
    const settings = resolveConfiguration({ program: file.fsPath }, projectFor(file.fsPath), settingDefaults(), p => p);
    const prg = outputPrg(file.fsPath, settings.outputFolder);
    if (await compiler.compile(file.fsPath, prg, settings.compilerArgs ?? []))
        vscode.window.setStatusBarMessage(`Oscar64: built ${path.relative(path.dirname(file.fsPath), prg)}`, 5000);
}

/** The include folders a file's compiler arguments add (-i=include): its project's, or the setting's. */
function includeArgs(file: string): string[] {
    const settings = resolveConfiguration({ program: file }, projectFor(file), settingDefaults(), p => p);
    return includeFolders(settings.compilerArgs ?? [], path.dirname(file));
}

/** The VSCode settings, for a launch without a project file. */
function settingDefaults(): SettingDefaults {
    return { compilerArgs: vscode.workspace.getConfiguration('bitMagicX16Oscar64').get<string[]>('compilerArgs', []) };
}

/** The oscar64.bitmagic.json a file is in: in its folder or one above, within its workspace folder. */
function projectFor(file: string): ProjectFile | undefined {
    const root = vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file))?.uri.fsPath;
    const found = findProjectFile(path.dirname(file), root);
    if (!found)
        return undefined;
    try {
        return readProjectFile(found);
    } catch (e: any) {
        output.appendLine(`Couldn't read ${found}: ${e.message}`);
        return undefined;
    }
}

/**
 * Offers to create an oscar64.bitmagic.json in the workspace folder, for the C file that's open (or main.c, or the
 * only .c there is). Returns it if it was made.
 */
async function createProjectFile(): Promise<vscode.Uri | undefined> {
    const active = vscode.window.activeTextEditor?.document.uri;
    const folder = (active && vscode.workspace.getWorkspaceFolder(active)) ?? vscode.workspace.workspaceFolders?.[0];
    if (!folder) {
        vscode.window.showInformationMessage(`Open a folder to create a ${projectFileName} in.`);
        return undefined;
    }

    let source = active && isSource(active.fsPath) ? path.relative(folder.uri.fsPath, active.fsPath) : undefined;
    if (!source) {
        const found = await vscode.workspace.findFiles(new vscode.RelativePattern(folder, '**/*.{c,cpp,cc}'), '**/{node_modules,build}/**', 50);
        const main = found.find(f => path.basename(f.fsPath).toLowerCase() === 'main.c');
        const only = found.length === 1 ? found[0] : undefined;
        source = (main ?? only) ? path.relative(folder.uri.fsPath, (main ?? only)!.fsPath) : 'main.c';
    }

    const create = 'Create';
    const answer = await vscode.window.showInformationMessage(
        `There's no ${projectFileName} in the workspace. Create one in ${folder.name}, for ${source}?`, create);
    if (answer !== create)
        return undefined;

    const file = vscode.Uri.joinPath(folder.uri, projectFileName);
    await vscode.workspace.fs.writeFile(file, Buffer.from(projectFile(source)));
    return file;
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

/**
 * A program ready to debug: C compiled first (unless compile is false), a .prg used as it is. Returns the .prg, or
 * undefined (having said why) if there isn't one with its .dbj.
 */
async function prepare(program: string, outputFolder: string | undefined, compilerArgs: string[], compile: boolean | undefined): Promise<string | undefined> {
    if (!fs.existsSync(program)) {
        vscode.window.showErrorMessage(`X16 Oscar64: the program '${program}' doesn't exist.`);
        return undefined;
    }

    let prg = program;
    if (isSource(program)) {
        prg = outputPrg(program, outputFolder);
        if (compile !== false) {
            await vscode.workspace.saveAll(false);
            if (!await compiler.compile(program, prg, compilerArgs))
                return undefined;
        } else if (!fs.existsSync(prg)) {
            vscode.window.showErrorMessage(`X16 Oscar64: there's no '${prg}' and compile is false.`);
            return undefined;
        }
    }

    const dbj = prg.replace(/\.prg$/i, '.dbj');
    if (!fs.existsSync(dbj)) {
        vscode.window.showErrorMessage(`X16 Oscar64: there's no debug information '${path.basename(dbj)}' next to '${path.basename(prg)}'. Build with Oscar64's -g option.`);
        return undefined;
    }
    return prg;
}

/**
 * The file to put on the SD card for a program: the .prg itself if it already has the name it has there, otherwise a
 * copy with that name, in a folder of the session's own.
 */
function sdCardCopy(prg: string, sdCardName: string, folder: string): string {
    const name = path.posix.basename(sdCardName);
    if (path.basename(prg).toLowerCase() === name.toLowerCase())
        return prg;

    fs.mkdirSync(folder, { recursive: true });
    const copy = path.join(folder, name);
    fs.copyFileSync(prg, copy);
    return copy;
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

    resolveDebugConfiguration(folder: vscode.WorkspaceFolder | undefined, config: vscode.DebugConfiguration): vscode.DebugConfiguration | undefined {
        // F5 with no launch.json: the C file that's open (with its project file, if it has one), or the workspace's
        // project
        if (!config.type && !config.request && !config.name) {
            const editor = vscode.window.activeTextEditor;
            if (editor && isSource(editor.document.fileName)) {
                // a file in a project of several programs debugs them all
                const project = projectFor(editor.document.fileName);
                if (project && hasPrograms(project))
                    return { type: 'oscar64', request: 'launch', name: 'Debug C on the X16', project: project.file };
                return { type: 'oscar64', request: 'launch', name: 'Debug C on the X16', program: editor.document.fileName };
            }

            const root = folder?.uri.fsPath ?? vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
            const project = root ? path.join(root, projectFileName) : undefined;
            if (project && fs.existsSync(project))
                return { type: 'oscar64', request: 'launch', name: 'Debug C on the X16', project };
            return config;
        }
        return config;
    }

    async resolveDebugConfigurationWithSubstitutedVariables(folder: vscode.WorkspaceFolder | undefined, config: vscode.DebugConfiguration): Promise<vscode.DebugConfiguration | undefined> {
        const launch = config as vscode.DebugConfiguration & OscarLaunchConfiguration;

        const workspaceFolder = folder?.uri.fsPath
            ?? (launch.program ? path.dirname(launch.program) : launch.project ? path.dirname(launch.project) : undefined);
        if (!workspaceFolder) {
            vscode.window.showErrorMessage(`X16 Oscar64: there's nothing to debug. Give the launch configuration a program, or a project (an ${projectFileName}).`);
            return undefined;
        }
        const resolve = (p: string) => path.isAbsolute(p) ? p : path.join(workspaceFolder, p);

        // the project: the one the configuration names (an oscar64.bitmagic.json, or a BitMagic project.json for the
        // machine only), or the program's oscar64.bitmagic.json
        const projectPath = launch.project
            ? resolve(launch.project)
            : findProjectFile(launch.program ? path.dirname(resolve(launch.program)) : workspaceFolder, folder?.uri.fsPath);
        let project: ProjectFile | undefined;
        if (projectPath) {
            try {
                project = readProjectFile(projectPath);
            } catch (e: any) {
                vscode.window.showErrorMessage(`X16 Oscar64: couldn't read '${projectPath}': ${e.message}`);
                return undefined;
            }
        }

        const oscar = resolveConfiguration(launch, project, settingDefaults(), resolve);
        if (!oscar.program) {
            vscode.window.showErrorMessage(project
                ? `X16 Oscar64: '${project.file}' doesn't say what to debug: set debugMode.settings.source to the C file, or programs for several.`
                : 'X16 Oscar64: the launch configuration has no program.');
            return undefined;
        }
        const program = oscar.program;

        // the project goes in the extension's storage, named for the program so each has its own
        const storage = (this.context.storageUri ?? this.context.globalStorageUri).fsPath;
        fs.mkdirSync(storage, { recursive: true });
        const hash = crypto.createHash('sha1').update(path.resolve(program).toLowerCase()).digest('hex').slice(0, 12);
        const name = `${path.basename(program, path.extname(program))}-${hash}`;

        let built: string | BuiltProgram[];
        if (oscar.programs) {
            // each program built, then put on the SD card with its name there
            await vscode.workspace.saveAll(false);
            const list: BuiltProgram[] = [];
            for (const p of oscar.programs) {
                const prg = await prepare(p.source ?? p.prg!, oscar.outputFolder, p.compilerArgs, oscar.compile);
                if (!prg)
                    return undefined;
                list.push({ prg, name: p.name, sdCardFile: sdCardCopy(prg, p.name, path.join(storage, `${name}-sdcard`)) });
            }
            built = list;
        } else {
            const prg = await prepare(program, oscar.outputFolder, oscar.compilerArgs ?? [], oscar.compile);
            if (!prg)
                return undefined;
            built = prg;
        }

        const assembly = debugModeAssembly(vscode.workspace.getConfiguration().get<string>('bitMagicX16Oscar64.debugModePath'), this.context.extensionPath);
        if (!fs.existsSync(assembly)) {
            vscode.window.showErrorMessage(`X16 Oscar64: the debugger isn't at '${assembly}'. Reinstall the extension, or check bitMagicX16Oscar64.debugModePath.`);
            return undefined;
        }

        const x16Project = buildProject(oscar, built, assembly, project?.project, project?.folder);
        const projectFile = path.join(storage, `${name}.json`);
        fs.writeFileSync(projectFile, JSON.stringify(x16Project, null, 4));

        const debugging = typeof built === 'string' ? built : built.map(b => `${b.prg} (${b.name})`).join(', ');
        output.appendLine(`Debugging ${debugging} (project ${projectFile})`);

        // BitMagic's adapter runs X16D, which loads the Oscar64 debug mode from the project
        return bitMagicConfiguration(config.name ?? 'Debug C on the X16', projectFile, workspaceFolder);
    }
}
