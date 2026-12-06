import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { projectFile, writeProject } from '../template';
import { readProjectFile, resolveConfiguration } from '../projectFile';

test('writes main.c, its project file and a launch.json', () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'x16oscar64-'));
    const { written, skipped } = writeProject(folder);

    assert.deepEqual(written, ['main.c', 'oscar64.bitmagic.json', path.join('.vscode', 'launch.json'), path.join('.vscode', 'extensions.json'),
        'cspell.json', path.join('.vscode', 'oscar64-words.txt')]);
    assert.deepEqual(skipped, []);
    assert.match(fs.readFileSync(path.join(folder, 'main.c'), 'utf8'), /int main\(void\)/);
    const launch = JSON.parse(fs.readFileSync(path.join(folder, '.vscode', 'launch.json'), 'utf8'));
    assert.equal(launch.configurations[0].type, 'oscar64');
    assert.equal(launch.configurations[0].program, undefined);
    assert.equal(launch.configurations[0].project, '${workspaceFolder}/oscar64.bitmagic.json');

    // the project debugs main.c
    const project = readProjectFile(path.join(folder, 'oscar64.bitmagic.json'));
    assert.equal(resolveConfiguration({}, project, { compilerArgs: [] }, p => p).program, path.join(folder, 'main.c'));
    const extensions = JSON.parse(fs.readFileSync(path.join(folder, '.vscode', 'extensions.json'), 'utf8'));
    assert.deepEqual(extensions.recommendations, ['yazwh0.bitmagic-x16oscar64', 'yazwh0.bitmagic-x16documentation']);
});

test("leaves files that are already there", () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'x16oscar64-'));
    fs.writeFileSync(path.join(folder, 'main.c'), 'mine');

    const { written, skipped } = writeProject(folder);
    assert.deepEqual(skipped, ['main.c']);
    assert.deepEqual(written, ['oscar64.bitmagic.json', path.join('.vscode', 'launch.json'), path.join('.vscode', 'extensions.json'),
        'cspell.json', path.join('.vscode', 'oscar64-words.txt')]);
    assert.equal(fs.readFileSync(path.join(folder, 'main.c'), 'utf8'), 'mine');
});

test('a project file names the Oscar64 debugger and the source, with forward slashes', () => {
    assert.deepEqual(JSON.parse(projectFile(path.join('src', 'game.c'))),
        { debugMode: { package: 'BitMagic.X16Oscar64.Debugger', settings: { source: 'src/game.c' } } });
});
