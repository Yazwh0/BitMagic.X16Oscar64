// What the menu tells the game: in golden RAM, after the menu's loader, where loading the game doesn't touch it.
#ifndef SHARED_H
#define SHARED_H

#define MENU_MAGIC 0x6d

struct Shared
{
    char from_menu; // MENU_MAGIC when the menu started the game, so it knows level is set
    char level;
};

#define SHARED ((struct Shared *)0x07f0)

#endif
