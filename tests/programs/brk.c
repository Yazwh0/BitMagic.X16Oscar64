// Test program for stopping on a BRK in C code.
#include <stdio.h>

int gValue = 5;

void crash(int a, int b)
{
	gValue = a + b;
	__asm { brk }
	gValue++;
}

int main(void)
{
	crash(3, 4);
	printf("DONE %d\n", gValue);
	return 0;
}
