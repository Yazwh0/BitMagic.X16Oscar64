// See menu.c.
#include <stdio.h>

int score;

int add(int a, int b)
{
    return a + b;
}

void play(void)
{
    for (char i = 0; i < 3; i++)
        score = add(score, i);
}

int main(void)
{
    play();
    printf("GAME %d\n", score);
    return 0;
}
