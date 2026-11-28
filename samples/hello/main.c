// Hello from Oscar64 on the Commander X16.
// Set a breakpoint on a line (click left of its number) and press F5.
#include <stdio.h>

struct Point
{
	int x, y;
};

struct Point points[4];
int total;

int square(int n)
{
	return n * n;
}

int main(void)
{
	for (char i = 0; i < 4; i++)
	{
		points[i].x = i;
		points[i].y = square(i);
		total += points[i].y;
	}

	printf("HELLO FROM OSCAR64\n");
	printf("TOTAL %d\n", total);
	return 0;
}
