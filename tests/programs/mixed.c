// Test program for a bytecode build (-bc) with some native functions.
#include <stdio.h>

int gTotal = 0;

__native int nativeAdd(int a, int b)
{
	int r = a + b;
	return r;
}

int bytecodeMul(int a, int b)
{
	int r = a * b;
	return r;
}

int main(void)
{
	int a = 6, b = 7;

	gTotal = nativeAdd(a, b);
	gTotal += bytecodeMul(a, b);

	printf("DONE %d\n", gTotal);

	return 0;
}
