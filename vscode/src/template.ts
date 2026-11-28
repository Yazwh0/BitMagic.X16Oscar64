// A starter project: a C program to try the debugger on, and a launch.json. No vscode dependency.
import * as fs from 'fs';
import * as path from 'path';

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

export const launchJson = `{
    "version": "0.2.0",
    "configurations": [
        {
            "type": "oscar64",
            "request": "launch",
            "name": "Debug main.c on the X16",
            "program": "\${workspaceFolder}/main.c"
        }
    ]
}
`;

/** Writes the project's files into a folder, leaving any that are already there. */
export function writeProject(folder: string): { written: string[]; skipped: string[] } {
    const files: [string, string][] = [
        ['main.c', mainC],
        [path.join('.vscode', 'launch.json'), launchJson],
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
