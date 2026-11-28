// Test program for stepping from C into assembler.
#include <stdio.h>

unsigned char gCounter = 0;

__asm bump
{
	inc gCounter
	inc gCounter
	rts
}

void callBump(void)
{
	__asm {
		jsr bump
	}
	gCounter += 10;
}

int main(void)
{
	callBump();
	printf("DONE %d\n", gCounter);
	return 0;
}
