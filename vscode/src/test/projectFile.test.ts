import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import * as path from 'path';
import { SettingDefaults, findProjectFile, get, hasPrograms, includeFolders, isOscarProject, readProjectFile, resolveConfiguration, sdCardName } from '../projectFile';
import { buildProject } from '../launch';

const defaults: SettingDefaults = { compilerArgs: ['-i=include'] };
const workspace = path.resolve('/work');
const fromWorkspace = (p: string) => path.resolve(workspace, p);

function project(settings: object, extra: object = {}, file = path.join(workspace, 'oscar64.bitmagic.json')) {
    return readProjectFile(file, JSON.stringify({ debugMode: { package: 'BitMagic.X16Oscar64.Debugger', settings }, ...extra }));
}

test('an Oscar64 project is named as one, or uses the Oscar64 debugger', () => {
    assert.equal(isOscarProject('C:/w/oscar64.bitmagic.json', {}), true);
    assert.equal(isOscarProject('C:/w/project.json', { debugMode: { package: 'BitMagic.X16Oscar64.Debugger' } }), true);
    assert.equal(isOscarProject('C:/w/project.json', { debugMode: { assembly: 'C:/dev/bin/BitMagic.X16Oscar64.Debugger.dll' } }), true);
    assert.equal(isOscarProject('C:/w/project.json', { debugMode: { package: 'BitMagic.X16Prog8.Debugger' } }), false);
    assert.equal(isOscarProject('C:/w/project.json', { sdCardFiles: [] }), false);
});

test('the project file is found in the folder or one above, no higher than the workspace', () => {
    const file = path.join(workspace, 'oscar64.bitmagic.json');
    const exists = (f: string) => f === file;

    assert.equal(findProjectFile(workspace, workspace, exists), file);
    assert.equal(findProjectFile(path.join(workspace, 'src', 'game'), workspace, exists), file);
    assert.equal(findProjectFile(path.join(workspace, 'src'), path.join(workspace, 'src'), exists), undefined);
    assert.equal(findProjectFile(path.resolve('/other'), undefined, exists), undefined);
});

test("a project's paths are from its folder, or its basePath", () => {
    const own = project({ source: 'src/main.c' });
    assert.equal(own.folder, workspace);
    assert.equal(own.project.basePath, workspace);

    const based = project({ source: 'main.c' }, { BasePath: 'code' });
    assert.equal(based.folder, path.join(workspace, 'code'));
    assert.equal(based.project.basePath, path.join(workspace, 'code'));
    assert.equal(based.project.BasePath, undefined, 'one basePath, whatever case it had');
    assert.equal(resolveConfiguration({}, based, defaults, fromWorkspace).program, path.join(workspace, 'code', 'main.c'));
});

test('a BitMagic project.json is kept as it is, with no Oscar64 settings', () => {
    const machine = readProjectFile(path.join(workspace, 'project.json'), '{ "basePath": "x", "memoryFillValue": 255 }');
    assert.equal(machine.settings, undefined);
    assert.equal(machine.project.basePath, 'x');

    const resolved = resolveConfiguration({ program: 'main.c' }, machine, defaults, fromWorkspace);
    assert.deepEqual(resolved.compilerArgs, ['-i=include'], 'the VSCode setting still applies');
});

test('project files can have comments, and keys in any case', () => {
    const p = readProjectFile(path.join(workspace, 'oscar64.bitmagic.json'), `{
        // the program
        "DebugMode": { "Settings": { "Source": "main.c", "STOPONENTRY": true, }, },
    }`);
    const resolved = resolveConfiguration({}, p, defaults, fromWorkspace);
    assert.equal(resolved.program, path.join(workspace, 'main.c'));
    assert.equal(resolved.stopOnEntry, true);
    assert.equal(get({ Abc: 1 }, 'abc'), 1);
});

test("the project's settings are used, with absolute paths", () => {
    const p = project({
        source: 'src/main.c', outputFolder: 'out', sourceFolder: 'elsewhere', compilerArgs: ['-dDEBUG'],
        stopOnEntry: true, run: false, onProgramEnd: 'terminate', renderOnStop: false,
    });
    const r = resolveConfiguration({}, p, defaults, fromWorkspace);

    assert.equal(r.program, path.join(workspace, 'src', 'main.c'));
    assert.equal(r.outputFolder, path.join(workspace, 'out'));
    assert.equal(r.sourceFolder, path.join(workspace, 'elsewhere'));
    assert.deepEqual(r.compilerArgs, ['-dDEBUG']);
    assert.equal(r.stopOnEntry, true);
    assert.equal(r.run, false);
    assert.equal(r.onProgramEnd, 'terminate');
    assert.equal(r.renderOnStop, false);
});

test("with a project the VSCode setting doesn't apply", () => {
    const r = resolveConfiguration({}, project({ source: 'main.c' }), defaults, fromWorkspace);

    assert.deepEqual(r.compilerArgs, []);
    assert.equal(r.stopOnEntry, undefined, 'left for buildProject to default');
});

test("the launch configuration wins, and its compiler arguments come after the project's", () => {
    const p = project({ source: 'main.c', compilerArgs: ['-dX=1'], stopOnEntry: true, outputFolder: 'out' });
    const r = resolveConfiguration({ program: 'other.c', compilerArgs: ['-dY=2'], stopOnEntry: false, outputFolder: 'mine' }, p, defaults, fromWorkspace);

    assert.equal(r.program, fromWorkspace('other.c'));
    assert.deepEqual(r.compilerArgs, ['-dX=1', '-dY=2']);
    assert.equal(r.stopOnEntry, false);
    assert.equal(r.outputFolder, fromWorkspace('mine'));
});

test("without a project it's the launch configuration and the VSCode setting, as before", () => {
    const r = resolveConfiguration({ program: 'main.c', compilerArgs: ['-x'] }, undefined, defaults, fromWorkspace);

    assert.equal(r.program, fromWorkspace('main.c'));
    assert.deepEqual(r.compilerArgs, ['-i=include', '-x']);
});

test("a project's program is a .prg built elsewhere, used if there's no source", () => {
    assert.equal(resolveConfiguration({}, project({ program: 'bin/game.prg' }), defaults, fromWorkspace).program, path.join(workspace, 'bin', 'game.prg'));
    assert.equal(resolveConfiguration({}, project({ source: 'main.c', program: 'bin/game.prg' }), defaults, fromWorkspace).program, path.join(workspace, 'main.c'));
    assert.equal(resolveConfiguration({}, project({}), defaults, fromWorkspace).program, undefined);
});

test('include folders come from -i= arguments, from the source folder', () => {
    assert.deepEqual(includeFolders(['-dX', '-i=include', '-i=../lib'], path.join(workspace, 'src')),
        [path.join(workspace, 'src', 'include'), path.join(workspace, 'lib')]);
});

test("X16D gets the project's machine settings, an absolute basePath and the extension's own debugger", () => {
    const p = project({ source: 'main.c', stopOnEntry: true }, { sdCardFiles: [{ source: 'data/*' }], memoryFillValue: 255 });
    const r = resolveConfiguration({}, p, defaults, fromWorkspace);
    const x16 = buildProject(r, path.join(workspace, 'build', 'main.prg'), 'C:/ext/debugmode/BitMagic.X16Oscar64.Debugger.dll', p.project, p.folder);

    assert.deepEqual(x16.sdCardFiles, [{ source: 'data/*' }]);
    assert.equal(x16.memoryFillValue, 255);
    assert.equal(x16.basePath, workspace);
    assert.deepEqual(Object.keys(x16.debugMode), ['assembly', 'settings'], 'no package, so X16D uses the extension\'s debugger');
    assert.equal(x16.debugMode.settings.stopOnEntry, true);
    assert.equal(x16.debugMode.settings.program, path.join(workspace, 'build', 'main.prg'));
});

test('several programs each have their source, name on the SD card and compiler arguments', () => {
    const p = project({
        outputFolder: 'out', compilerArgs: ['-dSHARED'],
        programs: [
            { filename: 'src/menu.c' },
            { filename: 'src/game.c', outputFilename: '/GAMES/GAME.PRG', compilerArgs: ['-dLEVELS=3'] },
            { program: 'prebuilt/tool.prg' },
            { outputFilename: 'NOTHING.PRG' }, // neither: left out
        ],
    });
    const r = resolveConfiguration({ compilerArgs: ['-dLAUNCH'] }, p, defaults, fromWorkspace);

    assert.ok(hasPrograms(p));
    assert.deepEqual(r.programs, [
        { source: path.join(workspace, 'src', 'menu.c'), prg: undefined, name: 'MENU.PRG', compilerArgs: ['-dSHARED', '-dLAUNCH'] },
        { source: path.join(workspace, 'src', 'game.c'), prg: undefined, name: 'GAMES/GAME.PRG', compilerArgs: ['-dSHARED', '-dLEVELS=3', '-dLAUNCH'] },
        { source: undefined, prg: path.join(workspace, 'prebuilt', 'tool.prg'), name: 'TOOL.PRG', compilerArgs: ['-dSHARED', '-dLAUNCH'] },
    ]);
    assert.equal(r.program, path.join(workspace, 'src', 'menu.c'), 'the first, to name the session after');
});

test('a program the launch configuration names is debugged by itself, with its own arguments', () => {
    const p = project({ compilerArgs: ['-dSHARED'], programs: [{ filename: 'menu.c' }, { filename: 'game.c', compilerArgs: ['-dGAME'] }] });

    const game = resolveConfiguration({ program: 'game.c' }, p, defaults, fromWorkspace);
    assert.equal(game.programs, undefined);
    assert.deepEqual(game.compilerArgs, ['-dSHARED', '-dGAME']);

    const other = resolveConfiguration({ program: 'other.c' }, p, defaults, fromWorkspace);
    assert.deepEqual(other.compilerArgs, ['-dSHARED']);
    assert.ok(!hasPrograms(project({ source: 'main.c' })));
});

test("a program's name on the SD card is its outputFilename, or its .prg's in capitals", () => {
    assert.equal(sdCardName(undefined, path.join(workspace, 'build', 'menu.prg')), 'MENU.PRG');
    assert.equal(sdCardName('  ', 'game.prg'), 'GAME.PRG');
    assert.equal(sdCardName('\\GAMES\\Game.prg', 'game.prg'), 'GAMES/Game.prg');
});

test('several programs go to the debugger, and onto the SD card after the project\'s own files', () => {
    const base = { sdCardFiles: [{ source: 'data/*.bin' }] };
    const x16 = buildProject({}, [
        { prg: 'C:/work/out/menu.prg', name: 'MENU.PRG', sdCardFile: 'C:/work/out/menu.prg' },
        { prg: 'C:/work/out/game.prg', name: 'GAMES/PLAY.PRG', sdCardFile: 'C:/store/sdcard/PLAY.PRG' },
    ], 'mode.dll', base, 'C:/work');

    assert.equal(x16.debugMode.settings.program, undefined);
    assert.deepEqual(x16.debugMode.settings.programs, [
        { program: path.resolve('C:/work/out/menu.prg'), outputFilename: 'MENU.PRG' },
        { program: path.resolve('C:/work/out/game.prg'), outputFilename: 'GAMES/PLAY.PRG' },
    ]);
    assert.deepEqual(x16.sdCardFiles, [
        { source: 'data/*.bin' },
        { source: path.resolve('C:/work/out/menu.prg') },
        { source: path.resolve('C:/store/sdcard/PLAY.PRG'), dest: 'GAMES' },
    ]);
    assert.deepEqual(base.sdCardFiles.length, 1, "the project read isn't changed");
});
