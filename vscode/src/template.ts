// A starter project: a C program to try the debugger on, and a launch.json. No vscode dependency.
import * as fs from 'fs';
import * as path from 'path';
import { cspellJson, wordList, wordListPath } from './spelling';

export const mainC = `// Hello from Oscar64 on the Commander X16.
// Set a breakpoint on a line (click left of its number) and press F5.
#include <stdio.h>

struct Point
{
\tint x, y;
};

struct Point points[4];
int total;

int square(int n)
{
\treturn n * n;
}

int main(void)
{
\tfor (char i = 0; i < 4; i++)
\t{
\t\tpoints[i].x = i;
\t\tpoints[i].y = square(i);
\t\ttotal += points[i].y;
\t}

\tprintf("HELLO FROM OSCAR64\\n");
\tprintf("TOTAL %d\\n", total);
\treturn 0;
}
`;

/** What to debug, and how, is in oscar64.bitmagic.json: the configuration only names it. */
export const launchJson = `{
    "version": "0.2.0",
    "configurations": [
        {
            "type": "oscar64",
            "request": "launch",
            "name": "Debug on the X16",
            "project": "\${workspaceFolder}/oscar64.bitmagic.json"
        }
    ]
}
`;

/**
 * An oscar64.bitmagic.json for a program: the Oscar64 debugger (named as a package, so X16D can run the project
 * without the extension) and the source. Everything else is at its default, and the settings page adds the rest.
 * @param source the C file with main in it, relative to the project file
 */
export function projectFile(source: string): string {
    return JSON.stringify({ debugMode: { package: 'BitMagic.X16Oscar64.Debugger', settings: { source: source.split(path.sep).join('/') } } }, null, 4) + '\n';
}

/** VSCode offers to install these when the project is opened without them: this extension, and the X16 docs. */
export const extensionsJson = `{
    "recommendations": [
        "yazwh0.bitmagic-x16oscar64",
        "yazwh0.bitmagic-x16documentation"
    ]
}
`;

/** Writes the project's files into a folder, leaving any that are already there. */
export function writeProject(folder: string): { written: string[]; skipped: string[] } {
    const files: [string, string][] = [
        ['main.c', mainC],
        ['oscar64.bitmagic.json', projectFile('main.c')],
        [path.join('.vscode', 'launch.json'), launchJson],
        [path.join('.vscode', 'extensions.json'), extensionsJson],
        ['cspell.json', cspellJson],
        [path.join(...wordListPath.split('/')), wordList],
    ];

    const written: string[] = [];
    const skipped: string[] = [];
    for (const [name, content] of files) {
        const file = path.join(folder, name);
        if (fs.existsSync(file)) {
            skipped.push(name);
            continue;
        }
        fs.mkdirSync(path.dirname(file), { recursive: true });
        fs.writeFileSync(file, content);
        written.push(name);
    }
    return { written, skipped };
}
