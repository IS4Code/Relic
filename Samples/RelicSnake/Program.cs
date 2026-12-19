using System.IO;
using RelicEngine.Assembler;
using RelicEngine.Execution;
using RelicEngine.Resources;
using RelicEngine.Sdl;

namespace RelicSnake;

static class Program
{
    const string source = """
        // RGBA
        green[]
            0.0 0.999 0.0 0.999
        end

        red[]
            0.999 0.0 0.0 0.999
        end

        blank[64000:f]                          // 160 * 100 * 4
        end

        screen[]
        end

        keys[]
        end

        random[]
        end

        waves[]                                 // amplitude per Hz
        end

        body[16000:i]                           // segment positions, a ring from tail to head
        end

        state[5:i 7:m]
        end

        // Positions are indices of a pixel's red channel
        hi := state[0]:i                        // head and tail as indices into body
        ti := state[1]:i
        next := state[2]:i                      // head's next position
        step := state[3]:i                      // position change per move
        apple := state[4]:i
        head := state[0]:m16000
        tail := state[1]:m16000
        frame := state[2]:m5                    // moves when 0
        moving := state[3]:m2
        eat := state[4]:m2
        dead := state[5]:m2
        taken := state[6]:m2

        main()
            gr.init(160, 100)
            bind(screen, $r:/dev/screen)
            bind(keys, $r:/dev/kbd)
            bind(random, $r:/dev/random)
            bind(waves, $r:/dev/waves)
            reset()
            : loop()
        end

        loop()
            keys[79]:m2 ? step = 4              // right
            keys[80]:m2 ? step = -4             // left
            keys[81]:m2 ? step = 640            // down
            keys[82]:m2 ? step = -640           // up
            frame += 1
            moving = frame == 0
            moving ? move()
            // Sounds fade out
            waves[1047]:f *= 0.85
            waves[1568]:f *= 0.8
            waves[98]:f *= 0.95
            waves[196]:f *= 0.94
            waves[294]:f *= 0.93
            waves[392]:f *= 0.92
            gr.present()
            : loop()
        end

        reset()
            block(copy, 64000, screen[]:f, blank[]:f)
            head = 0
            tail = 0
            body[0] = 32320                     // (50 * 160 + 80) * 4
            step = 4
            block(copy, 4, screen[32320]:f, green[]:f)
            : spawn()
        end

        move()
            hi = head
            next = body[hi] + step
            eat = screen[next]:f > 0.5
            // Tail moves unless eating
            ti = tail
            eat ? : advance()
            block(copy, 4, screen[body[ti]]:f, blank[]:f)
            tail += 1
            : advance()
        end

        advance()
            dead = screen[next + 1]:f > 0.5
            dead ? : on_dead()
            head += 1
            hi = head
            body[hi] = next
            block(copy, 4, screen[next]:f, green[]:f)
            eat ? : on_eat()
            :
        end

        on_dead()
            // G2 and harmonics
            waves[98]:f = 0.667
            waves[196]:f = 0.5
            waves[294]:f = 0.333
            waves[392]:f = 0.167
            : reset()
        end

        on_eat()
            // C6 and G6
            waves[1047]:f = 0.83
            waves[1568]:f = 0.555
            : spawn()
        end

        spawn()
            apple = random[0]:m16000
            apple *= 4
            taken = screen[apple + 1]:f > 0.5   // on the snake
            taken ? : spawn()
            block(copy, 4, screen[apple]:f, red[]:f)
            :
        end
        """;

    static void Main()
    {
        var assembler = new RelicAssembler();
        var program = assembler.Program;
        assembler.Assemble(new StringReader(source));
        assembler.Finish();
        using var media = new SdlMedia("RelicSnake");
        media.Volume = 0.1f;
        var fiber = new Fiber(program.EntryPoint!) { GraphicsSystem = media, InputSystem = media, AudioSystem = media };
        fiber.ResourceSystem = new StandardResources(fiber);
        while(!media.IsClosed)
        {
            fiber.Run();
        }
    }
}
