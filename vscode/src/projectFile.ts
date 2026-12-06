// oscar64.bitmagic.json: an Oscar64 project, as a BitMagic project file with the Oscar64 debugger's settings in its
// debugMode (see OscarSettings.cs and oscar64Project.schema.json). Finding and reading it, and working out what a
// launch uses from it, the launch configuration and the VSCode settings. No vscode dependency.
import * as fs from 'fs';
import * as path from 'path';
import { OscarLaunchConfiguration, parseJsonWithComments } from './launch';

export const projectFileName = 'oscar64.bitmagic.json';
export const debugModePackage = 'BitMagic.X16Oscar64.Debugger';

export interface ProjectFile {
    file: string;
    /** Where its relative paths are from: its basePath, or its own folder. */
    folder: string;
    /** The whole file; an Oscar64 project's basePath is made absolute. */
    project: any;
    /** debugMode.settings, if it's an Oscar64 project. */
    settings?: Record<string, unknown>;
}

/** Whether a project file is an Oscar64 project: named as one, or using the Oscar64 debugger. */
export function isOscarProject(file: string, project: any): boolean {
    if (path.basename(file).toLowerCase() === projectFileName)
        return true;
    const debugMode = project?.debugMode;
    if (typeof debugMode?.package === 'string')
        return debugMode.package.toLowerCase() === debugModePackage.toLowerCase();
    return typeof debugMode?.assembly === 'string' && path.basename(debugMode.assembly).toLowerCase() === `${debugModePackage.toLowerCase()}.dll`;
}

/** Reads a project file (an oscar64.bitmagic.json, or any BitMagic project.json). Throws if it can't be read. */
export function readProjectFile(file: string, text = fs.readFileSync(file, 'utf8')): ProjectFile {
    const project = parseJsonWithComments(text);
    if (typeof project !== 'object' || project === null || Array.isArray(project))
        throw new Error('it should hold a JSON object');

    const own = path.dirname(path.resolve(file));
    // a BitMagic project.json, for the machine: kept as it is, as X16D reads it (a relative basePath is from the
    // workspace), and given its own folder as basePath if it has none (buildProject)
    if (!isOscarProject(file, project))
        return { file, folder: own, project };

    // an Oscar64 project's paths are from its own folder, or its basePath, which is from its own folder too
    const basePath = get(project, 'basePath');
    const folder = typeof basePath === 'string' && basePath.trim().length > 0 ? path.resolve(own, basePath) : own;
    const copy = { ...project };
    for (const key of Object.keys(copy).filter(k => k.toLowerCase() === 'basepath'))
        delete copy[key];
    copy.basePath = folder;

    const settings = get(get(project, 'debugMode'), 'settings');
    return { file, folder, project: copy, settings: isObject(settings) ? settings : {} };
}

/** The oscar64.bitmagic.json in a folder or the nearest folder above it, going no higher than root if it's given. */
export function findProjectFile(folder: string, root?: string, exists: (file: string) => boolean = fs.existsSync): string | undefined {
    let current = path.resolve(folder);
    const top = root ? path.resolve(root).toLowerCase() : undefined;
    for (;;) {
        const file = path.join(current, projectFileName);
        if (exists(file))
            return file;
        const parent = path.dirname(current);
        if (current.toLowerCase() === top || parent === current)
            return undefined;
        current = parent;
    }
}

/** The VSCode settings a launch falls back to when there's no project file. */
export interface SettingDefaults {
    compilerArgs: string[];
}

/**
 * What a launch uses, with absolute paths: the launch configuration, then the project's settings, then (without a
 * project) the VSCode settings, then the defaults. With a project the VSCode settings don't apply: its settings left
 * out are the debugger's defaults, as its schema says. The compiler arguments are the project's (or the setting's)
 * followed by the launch configuration's.
 * @param resolve makes the launch configuration's paths absolute (from the workspace folder)
 */
export function resolveConfiguration(config: OscarLaunchConfiguration, project: ProjectFile | undefined, defaults: SettingDefaults,
    resolve: (p: string) => string): OscarLaunchConfiguration {
    const s = project?.settings;
    const fromProject = (p: unknown) => typeof p === 'string' && p.trim().length > 0 ? path.resolve(project!.folder, p) : undefined;
    const fromLaunch = (p: string | undefined) => p && p.trim().length > 0 ? resolve(p) : undefined;
    const bool = (name: string) => typeof get(s, name) === 'boolean' ? get(s, name) as boolean : undefined;
    const strings = (value: unknown) => Array.isArray(value) ? value.filter((i): i is string => typeof i === 'string') : [];

    const result: OscarLaunchConfiguration = {
        ...config,
        program: fromLaunch(config.program) ?? fromProject(get(s, 'source')) ?? fromProject(get(s, 'program')),
        outputFolder: fromLaunch(config.outputFolder) ?? fromProject(get(s, 'outputFolder')),
        sourceFolder: fromLaunch(config.sourceFolder) ?? fromProject(get(s, 'sourceFolder')),
        romFile: fromLaunch(config.romFile),
        compilerArgs: [...(s ? strings(get(s, 'compilerArgs')) : defaults.compilerArgs), ...(config.compilerArgs ?? [])],
        stopOnEntry: config.stopOnEntry ?? bool('stopOnEntry'),
        run: config.run ?? bool('run'),
        renderOnStop: config.renderOnStop ?? bool('renderOnStop'),
    };

    const onProgramEnd = get(s, 'onProgramEnd');
    result.onProgramEnd = config.onProgramEnd ?? (onProgramEnd === 'ready' || onProgramEnd === 'terminate' ? onProgramEnd : undefined);
    return result;
}

/**
 * The include folders compiler arguments add (-i=include), as Oscar64 finds them: from the folder it runs in, which
 * is the source's.
 */
export function includeFolders(compilerArgs: string[], sourceFolder: string): string[] {
    return compilerArgs.filter(a => a.startsWith('-i=')).map(a => path.resolve(sourceFolder, a.slice(3)));
}

function isObject(value: unknown): value is Record<string, unknown> {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** A key's value, ignoring case, as X16D and the debugger read project files. */
export function get(obj: unknown, name: string): unknown {
    if (!isObject(obj))
        return undefined;
    if (name in obj)
        return obj[name];
    const key = Object.keys(obj).find(k => k.toLowerCase() === name.toLowerCase());
    return key === undefined ? undefined : obj[key];
}
