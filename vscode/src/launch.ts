// Turns an oscar64 launch configuration into the compile step and the BitMagic X16D project that runs it.
// No vscode dependency, so it can be tested on its own.
import * as path from 'path';

export interface OscarLaunchConfiguration {
    /** The .c or .prg; the project file's source if not given. */
    program?: string;
    compile?: boolean;
    compilerArgs?: string[];
    outputFolder?: string;
    project?: string;
    stopOnEntry?: boolean;
    run?: boolean;
    onProgramEnd?: 'ready' | 'terminate';
    renderOnStop?: boolean;
    romFile?: string;
    sourceFolder?: string;
    /** Several programs, from the project file's debugMode.settings.programs (worked out, not from launch.json). */
    programs?: ProgramEntry[];
}

/** One of several programs to build and debug, with absolute paths. */
export interface ProgramEntry {
    /** The C file to compile, unless prg is a .prg already built. */
    source?: string;
    /** A .prg already built (with -g), with its .dbj next to it. */
    prg?: string;
    /** Its path on the SD card, without a leading '/', eg GAME.PRG or GAMES/GAME.PRG. */
    name: string;
    compilerArgs: string[];
}

/** One of several programs, built and ready to debug. */
export interface BuiltProgram {
    prg: string;
    /** Its path on the SD card, eg GAMES/GAME.PRG. */
    name: string;
    /** The file put on the SD card: the .prg, or a copy of it with the name it has there. */
    sdCardFile: string;
}

/** The settings the debug mode reads, see OscarSettings.cs. */
export interface DebugModeSettings {
    program?: string;
    programs?: { program: string; outputFilename: string }[];
    run: boolean;
    stopOnEntry: boolean;
    onProgramEnd: string;
    renderOnStop: boolean;
    sourceFolder?: string;
}

/** Whether the program is C to compile, rather than a .prg already built. */
export function isSource(program: string): boolean {
    return /\.(c|cpp|cc)$/i.test(program);
}

/** Where a C program's .prg goes: outputFolder, or a build folder next to it. */
export function outputPrg(program: string, outputFolder?: string): string {
    const folder = outputFolder && outputFolder.trim().length > 0 ? outputFolder : path.join(path.dirname(program), 'build');
    return path.join(folder, path.basename(program, path.extname(program)) + '.prg');
}

/**
 * Oscar64's arguments for a debug build: the X16, debug information, native code, and no optimisation
 * unless the extra arguments choose some (optimised code can't be followed well: locals vanish).
 */
export function compilerArguments(source: string, prg: string, extra: string[] = []): string[] {
    const args = ['-tm=x16', '-g', '-n'];
    if (!extra.some(a => /^-O[0-9sizaopx]*$/.test(a)))
        args.push('-O0');
    args.push(...extra, `-o=${prg}`, source);
    return args;
}

export interface CompilerMessage {
    file: string;
    line: number;
    column: number;
    severity: 'error' | 'warning';
    code: string;
    message: string;
}

/** Oscar64's messages, eg <c>C:/x/main.c(4, 9) : error 3005: Unknown identifier 'y'</c>. */
export function parseCompilerOutput(output: string): CompilerMessage[] {
    const messages: CompilerMessage[] = [];
    for (const line of output.split(/\r?\n/)) {
        const m = line.match(/^(.*)\((\d+), (\d+)\) : (error|warning) (\d+): (.*)$/);
        if (m)
            messages.push({ file: m[1], line: Number(m[2]), column: Number(m[3]), severity: m[4] as 'error' | 'warning', code: m[5], message: m[6].trim() });
    }
    return messages;
}

/**
 * Builds the X16D project: the user's project if they gave one, otherwise a minimal one, with its
 * debugMode set to the Oscar64 debug mode for the .prg, or for several programs. Several programs are put on the
 * SD card too, each with its name there (after the project's own sdCardFiles, so a fresh build replaces a copy).
 * @param prg the .prg, or several programs
 * @param baseProject the parsed contents of config.project, if there is one
 * @param projectFolder where config.project is, as relative paths in it are from there
 */
export function buildProject(config: OscarLaunchConfiguration, prg: string | BuiltProgram[], debugModeAssembly: string, baseProject?: any, projectFolder?: string): any {
    const project: any = baseProject ? { ...baseProject } : {};

    // the debug mode does its own loading and stepping, so X16D shouldn't stop at the reset vector
    // or write an AUTOBOOT.X16 for a program that isn't there
    project.startStepping = false;
    project.autobootRun = false;

    if (baseProject && projectFolder && !project.basePath)
        project.basePath = projectFolder;

    if (config.romFile)
        project.romFile = config.romFile;

    const settings: DebugModeSettings = {
        run: config.run ?? true,
        stopOnEntry: config.stopOnEntry ?? false,
        onProgramEnd: config.onProgramEnd ?? 'ready',
        renderOnStop: config.renderOnStop ?? true,
    };
    if (config.sourceFolder)
        settings.sourceFolder = path.resolve(config.sourceFolder);

    if (typeof prg === 'string') {
        settings.program = path.resolve(prg);
    } else {
        settings.programs = prg.map(p => ({ program: path.resolve(p.prg), outputFilename: p.name }));

        // the project's key, whatever its case, as X16D reads it ignoring case
        const key = Object.keys(project).find(k => k.toLowerCase() === 'sdcardfiles') ?? 'sdCardFiles';
        const files = Array.isArray(project[key]) ? [...project[key]] : [];
        for (const p of prg) {
            const folder = path.posix.dirname(p.name);
            files.push(folder === '.' ? { source: path.resolve(p.sdCardFile) } : { source: path.resolve(p.sdCardFile), dest: folder.replace(/\//g, '\\') });
        }
        project[key] = files;
    }

    project.debugMode = { assembly: debugModeAssembly, settings };
    return project;
}

/** The bmasm configuration BitMagic's own debug adapter is started with. */
export function bitMagicConfiguration(name: string, projectFile: string, workspaceFolder: string): any {
    return {
        type: 'bmasm',
        request: 'launch',
        name,
        program: projectFile,
        cwd: workspaceFolder,
        stopOnEntry: false,
        debugArgs: [],
        x16oscar64: true,
    };
}

/** Parses JSON with comments and trailing commas, as project.json files are allowed to have. */
export function parseJsonWithComments(text: string): any {
    let result = '';
    let inString = false;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        const next = text[i + 1];

        if (inString) {
            result += c;
            if (c === '\\') {
                result += next ?? '';
                i++;
            } else if (c === '"') {
                inString = false;
            }
            continue;
        }

        if (c === '"') {
            inString = true;
            result += c;
        } else if (c === '/' && next === '/') {
            while (i < text.length && text[i] !== '\n')
                i++;
            result += '\n';
        } else if (c === '/' && next === '*') {
            i += 2;
            while (i < text.length && !(text[i] === '*' && text[i + 1] === '/'))
                i++;
            i++;
        } else {
            result += c;
        }
    }

    result = result.replace(/,(\s*[}\]])/g, '$1');
    return JSON.parse(result);
}

/** Where the debug mode assembly is, from the setting (a dll or the folder it's in) or the extension. */
export function debugModeAssembly(setting: string | undefined, extensionPath: string): string {
    const name = 'BitMagic.X16Oscar64.Debugger.dll';
    if (setting && setting.trim().length > 0)
        return setting.toLowerCase().endsWith('.dll') ? setting : path.join(setting, name);
    return path.join(extensionPath, 'debugmode', name);
}
