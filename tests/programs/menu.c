// menu.c and game.c: two programs loaded one after the other at the X16's prompt, for the test of
// programs the debugger doesn't load itself. They're laid out differently, so their mains are at
// different addresses.
#include <stdio.h>

int choice;

void show(void)
{
    printf("MENU\n");
}

int main(void)
{
    show();
    choice = 1;
    return 0;
}
