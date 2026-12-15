// The game the menu loads: see menu.c. Its main returns to the menu's loader, which goes back to BASIC.
#include <stdio.h>
#include "shared.h"

int score;

int points(char level, char round)
{
    return level * 10 + round;
}

// two parameters, so both are in memory: a function with one gets it in the A and X registers, where the
// debugger can't show it
void play(char level, char rounds)
{
    for (char round = 0; round < rounds; round++)
        score += points(level, round);
}

int main(void)
{
    // started by the menu, or LOADed and RUN by hand
    char level = SHARED->from_menu == MENU_MAGIC ? SHARED->level : 1;
    SHARED->from_menu = 0;

    printf("GAME, LEVEL %d\n", level);
    play(level, 3);
    printf("SCORE %d\n", score);
    return 0;
}
