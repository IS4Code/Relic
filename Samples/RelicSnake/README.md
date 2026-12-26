# Relic Snake

A small Snake game written in Relic assembly and run by the Relic engine, with SDL3 for the window and the keyboard. It is the first sample of the engine's media API: the program draws by writing into memory and reads the keyboard from memory. It has no screen bounds checks on purpose, so leaving the screen produces glitches that follow from the machine's memory layout (see [Glitches](#glitches)).

## How it works

The whole game is the Relic program in `Program.cs`. The C# part only assembles it, creates the SDL media system and runs the program until the window is closed.

### Devices

The program reaches the hardware by binding anchors (Relic's memory blocks) to built-in resources with the `bind` intrinsic:

```
env.video(60, 160, 100)
env.audio(48000)
bind(screen, $r:/dev/screen)
bind(keys, $r:/dev/kbd)
bind(random, $r:/dev/random)
```

- `env.video(fps, width, height)` opens the window. The screen is 160×100 pixels, scaled up to fit the window, at 60 frames per second. Optional fourth and fifth arguments set the displayed aspect ratio (non-square pixels); without them the pixels are square. Calling it again reinitializes the screen.
- `env.audio(sampleRate)` starts the sound at 48 kHz; until then `/dev/waves` is empty.
- `/dev/screen` exposes the screen as fractionals (numbers in [0, 1)), four per pixel in the order red, green, blue, alpha, row by row. Pixel (x, y) starts at index `(y * 160 + x) * 4`. Writing a channel stores its top 8 bits in the screen surface, so reading it back gives the quantized value.
- `/dev/kbd` holds one `m2` value (0 or 1) per SDL scancode: 1 if the key was down at the last frame. The arrow keys are scancodes 79 (right), 80 (left), 81 (down) and 82 (up).
- `/dev/random` is a page of 4096 modulars and fractionals that get new random values on every read.
- `env.update()` shows the frame and waits for the next one, at the rate given to `env.video`. It also updates the keyboard. Once the window is closed, it stops the program.

### The program

- **Main loop.** `main` initializes the devices, calls `reset` and jumps to `loop`. `loop` updates the direction from the arrow keys, accepting only keys that turn (a key for the direction of the last move or its reverse is ignored, so holding it doesn't override a turn; a snake of length 1 may also reverse), counts frames with an `m5` counter (a counter modulo 5, so it moves every fifth frame), calls `move` when the counter wraps to 0, calls `env.update()` and jumps back to itself. Relic has no loops or labels: a tail jump (`: loop()`) replaces the current frame, so this runs forever in constant stack.
- **Positions.** A position is the index of a pixel's red channel, so moving right adds 4, moving left subtracts 4, moving down adds 640 (one row) and moving up subtracts 640. A position is just a number, and nothing checks that it stays on the screen.
- **The body** is a ring buffer `body[16000:i]` of positions. The `m16000` counters `head` and `tail` index it and wrap around by themselves.
- **Collisions are read from the screen.** A pixel whose red channel is above 0.5 is an apple, and one whose green channel is above 0.5 is the snake. `move` checks for an apple first. If there is none, it erases the tail and moves it forward. Then `advance` checks for the snake: a hit jumps to `reset`, otherwise it moves the head and draws it. Since the tail moves before the check, a snake of length 2 can turn around onto its own tail.
- **Drawing** copies a 4-channel colour with `block(copy, 4, screen[pos]:f, green[]:f)`. Erasing copies the first pixel of `blank[]`, a zeroed buffer as big as the screen, and `reset` clears the screen by copying all of `blank[]` over it.
- **Apples.** `spawn` reads `random[0]:m16000`, a random pixel number, and multiplies it by 4. It tries again if that pixel is part of the snake.

### Saving

F5 saves the game and F9 loads a save, each through a file dialog (Relic savegames, `.rsv`). Saving works only in single-player mode.

### Multiplayer

`RelicSnake server <IP:port>` hosts a game with the local player as player 0, `RelicSnake dedicated <IP:port>` hosts one without a local player (it waits for the first player and shows the shared screen), and `RelicSnake client <IP:port>` joins a game. A joining player gets the whole game state on the next frame and is given the first free player number. Player 0 steers the green snake and player 1 the yellow one (`/dev/kbd/1`), each with the arrow keys. `reset` creates the yellow snake only if `/dev/kbd/1` is not empty (player 1 is connected; the extent is read with `#keys2:m2`), otherwise only the green snake, in the middle of the screen. So a player joining or leaving changes the snakes at the next restart. The server sets the pace; clients follow it.

- **Saving.** `loop` calls `env.save(loaded)` in the first frame F5 is down (the previous state is kept in `saving`). The engine writes 1 into `loaded`, takes a snapshot of the whole machine (memory, the devices' state, the random generator and where the code continues), then writes 0 and asks for a file. So the game continues after a save with `loaded` = 0.
- **Loading.** `env.load()` replaces everything with the saved snapshot, so the code continues right after the `env.save` that made it, now with `loaded` = 1. Snake uses the flag to count F9 as already down, which stops a held F9 from loading again in the next frame.

## Glitches

Relic is built so that anomalous operations never crash. Instead they do something consistent, which turns bugs into glitches. Snake has no bounds checks, so a position outside the screen is still a valid index. It wraps around Relic's memory, which is a ring of all anchors in declaration order. All fractionals of the program form one ring of 132107 elements. Relative to the start of `screen`:

| Offset | What is there |
|---|---|
| 0 – 63999 | the screen |
| 64000 – 68095 | `random[]`, bound to `/dev/random` |
| 68096 – 68098 | the `0.5` thresholds in the constant pools of `move`, `advance` and `spawn` |
| 68099 – 68102 | `green[]`, the snake's colour |
| 68103 – 68106 | `red[]`, the apples' colour |
| 68107 – 132106 | `blank[]` |
| 132107 | the screen again |

This explains what happens at each edge:

- **Right edge:** the snake enters from the left one row below, since a position is a plain index into the rows.
- **Left edge:** the snake enters from the right one row above.
- **Bottom edge:** the snake moves into `random[]`, which has new values on every read. Each move "hits the snake" with probability 1/2 (a green channel above 0.5), so the game restarts almost at once. With probability 1/2 the snake "eats" a random apple too.
- **Top edge:** the snake moves into the last row of `blank[]`, which is invisible and harmless. It crawls up through all 100 rows of the buffer for about 8 seconds, drawing and erasing itself there, then reaches `random[]` and dies. The restart copies `blank[]` over the screen, snake included, so tiles appear at the top of the screen: one less than the snake's length, because the tail was already erased and the dead head is never drawn.
- **Top edge in the leftmost column ("infinisnake"):** the snake passes `blank[0..3]`, the very pixel that erasing copies, and paints it green. From then on erasing the tail draws snake, so the snake never loses its tail and spreads over every tile it visits. Every restart also paints the top-left pixel green. This lasts until the program is restarted.
- **Left edge, then top edge:** crossing the left edge puts the snake in the rightmost column. From there, the move above the top of `blank[]` lands exactly on `red[]`. Its red channel makes it an apple, so the snake eats the colour of apples and paints it green, and from then on apples appear as snake tiles.
  - A longer snake usually dies before its tail erases that spot.
  - A snake of length 1 erases it with the next move, which copies zeros over `red[]`, so the apples turn black and invisible.

Changing the declaration order, the sizes or the number of fractional literals in the program changes the layout, and so which glitch happens where.
