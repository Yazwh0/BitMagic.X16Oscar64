// Test program for the debugger: one of each kind of variable, with known values.
#include <stdio.h>

enum Colour { RED, GREEN = 5, BLUE };

struct Point
{
	int x, y;
};

struct Shape
{
	char name[8];
	struct Point origin;
	enum Colour colour;
	float scale;
	struct Point * next;
};

union Bits
{
	unsigned long l;
	unsigned int w[2];
	unsigned char b[4];
};

// globals
char gChar = -5;
unsigned char gUChar = 200;
int gInt = -1234;
unsigned gUInt = 54321u;
long gLong = -100000l;
unsigned long gULong = 3000000000ul;
float gFloat = 3.25f;
bool gBool = true;
enum Colour gColour = BLUE;
int gArray[10] = {0, 1, 4, 9, 16, 25, 36, 49, 64, 81};
struct Point gPoint = {10, -20};
struct Shape gShape = {"square", {3, 4}, GREEN, 1.5f, &gPoint};
union Bits gBits;
int * gPtr = &gInt;
const char * gText = "hello";

static int sCounter = 0;

int square(int v)
{
	int r = v * v;
	return r;
}

int factorial(int n)
{
	int result;
	if (n <= 1)
		result = 1;
	else
		result = n * factorial(n - 1);
	return result;
}

long manyParams(char a, int b, long c, unsigned char d, int e, int f, float g)
{
	long total = a + b + c + d + e + f;
	total += (long)g;
	return total;
}

void movePoint(struct Point * p, int dx, int dy)
{
	p->x += dx;
	p->y += dy;
}

int sumArray(const int * a, char n)
{
	int sum = 0;
	for (char i = 0; i < n; i++)
		sum += a[i];
	return sum;
}

void counter(void)
{
	static int calls = 0;
	calls++;
	sCounter += calls;
}

void nested(int depth)
{
	int outer = depth * 2;
	{
		int inner = outer + 1;
		{
			int innermost = inner + 1;
			gInt = innermost;
		}
		gInt += inner;
	}
	gInt += outer;
}

// recursive with a big frame, to see whether a frame pointer is used
int bigFrame(int n)
{
	char buf[300];
	buf[0] = n;
	buf[299] = n + 1;
	if (n > 0)
		return buf[0] + buf[299] + bigFrame(n - 1);
	return buf[299];
}

// touches the globals so they aren't dropped
void useGlobals(void)
{
	gChar++;
	gUChar++;
	gULong++;
	gBool = !gBool;
	gColour = gColour == BLUE ? RED : BLUE;
	gShape.origin.x++;
	gShape.next->y++;
	gShape.scale *= 2;
	gShape.name[0] = 'S';
	(*gPtr)++;
	gUChar += gText[0];
}

int main(void)
{
	int local = 42;
	struct Point lp = {7, 8};
	float lf = 0.5f;

	gBits.l = 0x12345678ul;

	local = square(local);
	gInt = factorial(5);
	gLong = manyParams(1, 2, 3, 4, 5, 6, 7.0f);
	movePoint(&lp, 1, 2);
	movePoint(&gPoint, -1, -2);
	gUInt = sumArray(gArray, 10);
	counter();
	counter();
	counter();
	nested(3);
	useGlobals();
	gInt = bigFrame(2);
	lf *= gFloat;
	gFloat = lf;

	printf("DONE %d %d %d\n", local, gInt, lp.x);

	return 0;
}
