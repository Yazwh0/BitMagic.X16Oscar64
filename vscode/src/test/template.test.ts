import { test } from 'node:test';
import * as assert from 'node:assert/strict';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { writeProject } from '../template';

test('writes main.c and a launch.json', () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'x16oscar64-'));
    const { written, skipped } = writeProject(folder);

    assert.deepEqual(written, ['main.c', path.join('.vscode', 'launch.json'), path.join('.vscode', 'extensions.json'),
        'cspell.json', path.join('.vscode', 'oscar64-words.txt')]);
    assert.deepEqual(skipped, []);
    assert.match(fs.readFileSync(path.join(folder, 'main.c'), 'utf8'), /int main\(void\)/);
    const launch = JSON.parse(fs.readFileSync(path.join(folder, '.vscode', 'launch.json'), 'utf8'));
    assert.equal(launch.configurations[0].type, 'oscar64');
    assert.equal(launch.configurations[0].program, '${workspaceFolder}/main.c');
    const extensions = JSON.parse(fs.readFileSync(path.join(folder, '.vscode', 'extensions.json'), 'utf8'));
    assert.deepEqual(extensions.recommendations, ['yazwh0.bitmagic-x16oscar64', 'yazwh0.bitmagic-x16documentation']);
});

test("leaves files that are already there", () => {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'x16oscar64-'));
    fs.writeFileSync(path.join(folder, 'main.c'), 'mine');

    const { written, skipped } = writeProject(folder);
    assert.deepEqual(skipped, ['main.c']);
    assert.deepEqual(written, [path.join('.vscode', 'launch.json'), path.join('.vscode', 'extensions.json'),
        'cspell.json', path.join('.vscode', 'oscar64-words.txt')]);
    assert.equal(fs.readFileSync(path.join(folder, 'main.c'), 'utf8'), 'mine');
});
