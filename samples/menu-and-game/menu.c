// A menu that loads and runs another program, GAME.PRG: an example of debugging several programs in one session.
// oscar64.bitmagic.json lists both, so F5 builds them, puts them on the SD card and runs this one. Set a breakpoint
// in game.c too: it's set as soon as the menu loads the game.
#include <stdio.h>
#include <string.h>
#include "shared.h"

// The menu can't load GAME.PRG itself: the game goes to $0801 too, so loading it would overwrite the menu's own
// code halfway through. So this little loader is copied to golden RAM ($0400), which nothing loaded at $0801
// touches. It loads the game, runs it, and goes back to BASIC when the game's main returns.
#define LOADER ((char *)0x0400)
#define LOADER_NAME ((char *)0x0430)

static const char loader[] = {
    0xa9, 0x00,       // lda #length      the name's length, filled in below
    0xa2, 0x30,       // ldx #<$0430      the name
    0xa0, 0x04,       // ldy #>$0430
    0x20, 0xbd, 0xff, // jsr SETNAM
    0xa9, 0x01,       // lda #1           logical file 1
    0xa2, 0x08,       // ldx #8           the SD card
    0xa0, 0x01,       // ldy #1           load where the file's header says: $0801
    0x20, 0xba, 0xff, // jsr SETLFS
    0xa9, 0x00,       // lda #0           load rather than verify
    0x20, 0xd5, 0xff, // jsr LOAD
    0xb0, 0x03,       // bcs back         it didn't load
    0x20, 0x0d, 0x08, // jsr $080d        run it, as BASIC's SYS 2061 would
    0xa2, 0xff,       // back: ldx #$ff   the menu's calls went with its code,
    0x9a,             // txs              so start the stack again
    0x18,             // clc              warm start:
    0x4c, 0x47, 0xff, // jmp enter_basic  back to READY
};

/** Loads a program from the SD card and runs it, in place of this one. Doesn't come back. */
void run_program(const char * name)
{
    memcpy(LOADER, loader, sizeof(loader));
    LOADER[1] = strlen(name);
    strcpy(LOADER_NAME, name);

    __asm { jmp $0400 }
}

char choose_level(void)
{
    char level = 1;
    for (char i = 0; i < 3; i++)
        level += i;
    return level;
}

int main(void)
{
    printf("MENU\n");

    // the game reads what the menu chose from golden RAM, which survives the load
    SHARED->level = choose_level();
    SHARED->from_menu = MENU_MAGIC;

    printf("STARTING LEVEL %d\n", SHARED->level);
    run_program("GAME.PRG");
    return 0;
}
