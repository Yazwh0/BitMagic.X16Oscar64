import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import * as path from 'path';
import { bitMagicConfiguration, buildProject, compilerArguments, debugModeAssembly, isSource, outputPrg, parseCompilerOutput, parseJsonWithComments } from '../launch';

test('C is compiled, a .prg is not', () => {
    assert.equal(isSource('C:/work/main.c'), true);
    assert.equal(isSource('C:/work/MAIN.C'), true);
    assert.equal(isSource('C:/work/game.cpp'), true);
    assert.equal(isSource('C:/work/build/main.prg'), false);
});

test('the .prg goes in a build folder next to the source, or the output folder', () => {
    assert.equal(outputPrg('C:/work/main.c'), path.join('C:/work', 'build', 'main.prg'));
    assert.equal(outputPrg('C:/work/main.c', 'C:/out'), path.join('C:/out', 'main.prg'));
    assert.equal(outputPrg('C:/work/main.c', '  '), path.join('C:/work', 'build', 'main.prg'));
});

test('a debug build: the X16, -g, native code and no optimisation', () => {
    assert.deepEqual(compilerArguments('main.c', 'build/main.prg'), ['-tm=x16', '-g', '-n', '-O0', '-o=build/main.prg', 'main.c']);
});

test('extra arguments are kept, and an -O option of their own replaces -O0', () => {
    assert.deepEqual(compilerArguments('main.c', 'm.prg', ['-i=inc', '-dDEBUG']), ['-tm=x16', '-g', '-n', '-O0', '-i=inc', '-dDEBUG', '-o=m.prg', 'main.c']);
    assert.deepEqual(compilerArguments('main.c', 'm.prg', ['-O2']), ['-tm=x16', '-g', '-n', '-O2', '-o=m.prg', 'main.c']);
    assert.deepEqual(compilerArguments('main.c', 'm.prg', ['-Os']), ['-tm=x16', '-g', '-n', '-Os', '-o=m.prg', 'main.c']);
});

test("Oscar64's messages are read for the Problems view", () => {
    const output = [
        'C:/work/main.c(4, 9) : error 3005: Unknown identifier \'y\'',
        'something else',
        'C:/work/lib/util.h(12, 1) : warning 1234: Unused variable',
    ].join('\r\n');

    assert.deepEqual(parseCompilerOutput(output), [
        { file: 'C:/work/main.c', line: 4, column: 9, severity: 'error', code: '3005', message: 'Unknown identifier \'y\'' },
        { file: 'C:/work/lib/util.h', line: 12, column: 1, severity: 'warning', code: '1234', message: 'Unused variable' },
    ]);
    assert.deepEqual(parseCompilerOutput(''), []);
});

test('a program on its own gets a minimal project', () => {
    const project = buildProject({ program: 'C:/work/main.c' }, 'C:/work/build/main.prg', 'C:/ext/debugmode/BitMagic.X16Oscar64.Debugger.dll');

    assert.equal(project.startStepping, false);
    assert.equal(project.autobootRun, false);
    assert.equal(project.debugMode.assembly, 'C:/ext/debugmode/BitMagic.X16Oscar64.Debugger.dll');
    assert.deepEqual(project.debugMode.settings, {
        program: path.resolve('C:/work/build/main.prg'),
        run: true,
        stopOnEntry: false,
        onProgramEnd: 'ready',
        renderOnStop: true,
    });
});

test('settings are passed through', () => {
    const project = buildProject(
        { program: 'a.c', stopOnEntry: true, run: false, onProgramEnd: 'terminate', renderOnStop: false, romFile: 'rom.bin', sourceFolder: 'src' },
        'a.prg', 'mode.dll');

    assert.equal(project.romFile, 'rom.bin');
    assert.equal(project.debugMode.settings.stopOnEntry, true);
    assert.equal(project.debugMode.settings.run, false);
    assert.equal(project.debugMode.settings.onProgramEnd, 'terminate');
    assert.equal(project.debugMode.settings.renderOnStop, false);
    assert.equal(project.debugMode.settings.sourceFolder, path.resolve('src'));
});

test("a user's project is kept, with the debug mode added", () => {
    const base = { sdCardFiles: [{ source: 'x.prg' }], startStepping: true, debugMode: { assembly: 'old.dll' } };
    const project = buildProject({ program: 'a.c' }, 'a.prg', 'mode.dll', base, 'C:/work');

    assert.deepEqual(project.sdCardFiles, [{ source: 'x.prg' }]);
    assert.equal(project.startStepping, false);
    assert.equal(project.basePath, 'C:/work');
    assert.equal(project.debugMode.assembly, 'mode.dll');
    assert.equal(base.debugMode.assembly, 'old.dll', 'the original is not changed');
});

test('the BitMagic configuration runs the project, marked as ours', () => {
    const config = bitMagicConfiguration('Debug', 'C:/s/p.json', 'C:/work');
    assert.equal(config.type, 'bmasm');
    assert.equal(config.program, 'C:/s/p.json');
    assert.equal(config.cwd, 'C:/work');
    assert.equal(config.x16oscar64, true);
});

test('project files can have comments and trailing commas', () => {
    const parsed = parseJsonWithComments(`{
        // a comment
        "source": "http://example/x", /* block */
        "list": [1, 2,],
        "text": "a // not a comment",
    }`);
    assert.deepEqual(parsed, { source: 'http://example/x', list: [1, 2], text: 'a // not a comment' });
});

test('the debug mode comes from the setting or the extension', () => {
    assert.equal(debugModeAssembly('', 'C:/ext'), path.join('C:/ext', 'debugmode', 'BitMagic.X16Oscar64.Debugger.dll'));
    assert.equal(debugModeAssembly('C:/dev/bin', 'C:/ext'), path.join('C:/dev/bin', 'BitMagic.X16Oscar64.Debugger.dll'));
    assert.equal(debugModeAssembly('C:/dev/my.dll', 'C:/ext'), 'C:/dev/my.dll');
});
