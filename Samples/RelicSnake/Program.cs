using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using RelicEngine.Assembler;
using RelicEngine.Execution;
using RelicEngine.Media;
using RelicEngine.Networking;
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

        yellow[]
            0.999 0.999 0.0 0.999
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
        
        keys2[]
        end

        random[]
        end

        waves[]                                 // amplitude per Hz
        end

        // Playtune bytestream: wait (2 bytes, ms), 0x9g note (generator g plays it), 0x8g (g stops), 0xF0 (end)
        music.score[]
        end

        // Hz per MIDI note
        music.hertz[]
            8 9 9 10 10 11 12 12 13 14 15 15 16 17 18 19
            21 22 23 24 26 28 29 31 33 35 37 39 41 44 46 49
            52 55 58 62 65 69 73 78 82 87 92 98 104 110 117 123
            131 139 147 156 165 175 185 196 208 220 233 247 262 277 294 311
            330 349 370 392 415 440 466 494 523 554 587 622 659 698 740 784
            831 880 932 988 1047 1109 1175 1245 1319 1397 1480 1568 1661 1760 1865 1976
            2093 2217 2349 2489 2637 2794 2960 3136 3322 3520 3729 3951 4186 4435 4699 4978
            5274 5588 5920 6272 6645 7040 7459 7902 8372 8870 9397 9956 10548 11175 11840 12544
        end

        music.playing[7:i]                      // Hz per generator
        end

        music.state[4:i 1:m]
        end

        music.at := music.state[0]:i            // position in the score
        music.clock := music.state[1]:i         // time to catch up, in ms / 60
        music.command := music.state[2]:i
        music.value := music.state[3]:i
        music.test := music.state[0]:m2

        body[16000:i]                           // segment positions, a ring from tail to head
        end
        
        body2[16000:i]
        end

        state[10:i 13:m]
        end

        // Positions are indices of a pixel's red channel
        hi := state[0]:i                        // head and tail as indices into body
        ti := state[1]:i
        next := state[2]:i                      // head's next position
        step := state[3]:i                      // position change per move
        step2 := state[4]:i
        apple := state[5]:i
        back := state[6]:i                      // reverse of the last move, 0 at length 1
        back2 := state[7]:i
        ahead := state[8]:i                     // step of the last move
        ahead2 := state[9]:i
        head := state[0]:m16000
        tail := state[1]:m16000
        head2 := state[2]:m16000
        tail2 := state[3]:m16000
        frame := state[4]:m5                    // moves when 0
        moving := state[5]:m2
        eat := state[6]:m2
        dead := state[7]:m2
        taken := state[8]:m2
        turn := state[9]:m2                     // key allowed and pressed
        saving := state[10]:m2                  // F5 down in the last frame
        loading := state[11]:m2                 // F9 down in the last frame
        loaded := state[12]:m2                  // resumed by a load

        main()
            env.video(60, 160, 100)
            env.audio(48000)
            bind(screen, $r:/dev/screen)
            bind(keys, $r:/dev/kbd)
            bind(keys2, $r:/dev/kbd/1)
            bind(random, $r:/dev/random)
            bind(waves, $r:/dev/waves)
            bind(music.score, $r:music/entertainer)
            reset()
            : loop()
        end

        loop()
            // Save on F5, load on F9, once per press
            turn = keys[62]:m2 > saving
            saving = keys[62]:m2
            turn ? env.save(loaded)
            // F9 still down after a load
            loaded ? loading = 1
            loaded = 0
            turn = keys[66]:m2 > loading
            loading = keys[66]:m2
            turn ? env.load()

            turn = ahead != 4 != back      // neither forwards nor backwards
            turn *= keys[79]:m2
            turn ? step = 4                  // right
            turn = ahead != -4 != back      // neither forwards nor backwards
            turn *= keys[80]:m2
            turn ? step = -4                  // left
            turn = ahead != 640 != back      // neither forwards nor backwards
            turn *= keys[81]:m2
            turn ? step = 640                  // down
            turn = ahead != -640 != back      // neither forwards nor backwards
            turn *= keys[82]:m2
            turn ? step = -640                  // up

            turn = ahead2 != 4 != back2      // neither forwards nor backwards
            turn *= keys2[79]:m2
            turn ? step2 = 4                  // right
            turn = ahead2 != -4 != back2      // neither forwards nor backwards
            turn *= keys2[80]:m2
            turn ? step2 = -4                  // left
            turn = ahead2 != 640 != back2      // neither forwards nor backwards
            turn *= keys2[81]:m2
            turn ? step2 = 640                  // down
            turn = ahead2 != -640 != back2      // neither forwards nor backwards
            turn *= keys2[82]:m2
            turn ? step2 = -640                  // up

            frame += 1
            moving = frame == 0
            moving ? move()
            // Sounds fade out
            waves[1040]:f *= 0.85
            waves[1560]:f *= 0.8
            waves[95]:f *= 0.95
            waves[190]:f *= 0.94
            waves[285]:f *= 0.93
            waves[380]:f *= 0.92
            music()
            env.update()
            : loop()
        end

        reset()
            block(copy, 64000, screen[]:f, blank[]:f)
            block(copy, 24000, waves[]:f, blank[]:f)

            // Below G2 and harmonics, off the notes
            waves[95]:f = 0.667
            waves[190]:f = 0.5
            waves[285]:f = 0.333
            waves[380]:f = 0.167

            head = 0
            tail = 0
            back = 0
            body[0] = 32200                     // (50 * 160 + 50) * 4
            step = 4
            ahead = 4
        
            head2 = 0
            tail2 = 0
            back2 = 0
            body2[0] = 32400                     // (50 * 160 + 100) * 4
            step2 = -4
            ahead2 = -4
        
            block(copy, 4, screen[body[0]]:f, green[]:f)
            block(copy, 4, screen[body2[0]]:f, yellow[]:f)
            : spawn()
        end

        // Green moves and draws first, then yellow
        move()
            : move.first()
        end

        move.first()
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
            ahead = step
            back = -step
            // Length 1 may turn back
            turn = head == tail
            turn ? back = 0
            block(copy, 4, screen[next]:f, green[]:f)
            eat ? on_eat()
            : move.second()
        end

        move.second()
            hi = head2
            next = body2[hi] + step2
            eat = screen[next]:f > 0.5
            // Tail moves unless eating
            ti = tail2
            eat ? : advance2()
            block(copy, 4, screen[body2[ti]]:f, blank[]:f)
            tail2 += 1
            : advance2()
        end

        advance2()
            dead = screen[next + 1]:f > 0.5
            dead ? : on_dead()
            head2 += 1
            hi = head2
            body2[hi] = next
            ahead2 = step2
            back2 = -step2
            // Length 1 may turn back
            turn = head2 == tail2
            turn ? back2 = 0
            block(copy, 4, screen[next]:f, yellow[]:f)
            eat ? : on_eat()
            :
        end

        on_dead()
            : reset()
        end

        on_eat()
            // Below C6 and G6, off the notes
            waves[1040]:f = 0.83
            waves[1560]:f = 0.555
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

        // One frame of the score
        music()
            clock += 1000                       // 60 frames a second
            : music.play()
        end

        music.play()
            test = clock > 0
            test ? : music.read()
            :
        end

        music.read()
            command = score[at]:m256
            test = command < 128
            test ? : music.wait()
            test = command >= 240
            test ? : music.restart()
            test = command >= 144
            test ? : music.start()
            : music.stop()
        end

        music.wait()
            value = score[at + 1]:m256 * 60
            clock -= value
            value = command * 15360             // 256 * 60
            clock -= value
            at += 2
            : music.play()
        end

        music.start()
            command -= 144
            waves[playing[command]]:f = 0.0
            value = score[at + 1]:m256
            value = hertz[value]
            playing[command] = value
            waves[value]:f = 0.2
            at += 2
            : music.play()
        end

        music.stop()
            command -= 128
            waves[playing[command]]:f = 0.0
            playing[command] = 0
            at += 1
            : music.play()
        end

        music.restart()
            at = 0
            : music.play()
        end
        """;

    static Func<Stream> EmbeddedResource(string name)
    {
        return () => typeof(Program).Assembly.GetManifestResourceStream(name) ?? Stream.Null;
    }

    static readonly Guid GameId = new("b08e1a88-7465-41d3-9f96-f1a831958c13");

    static int Main(string[] args)
    {
        IPEndPoint? endPoint = null;
        int players = 1;
        bool server = args.Length > 0 && args[0].Equals("server", StringComparison.OrdinalIgnoreCase);
        bool client = args.Length > 0 && args[0].Equals("client", StringComparison.OrdinalIgnoreCase);
        if(
            (args.Length > 0 || server || client) &&
            (args.Length != 3 || !(server || client) || !IPEndPoint.TryParse(args[1], out endPoint) || !Int32.TryParse(args[2], out players) || players < 1 || players > UInt16.MaxValue)
        )
        {
            Console.Error.WriteLine("Usage: RelicSnake [server|client <IP:port> <number of players>]");
            return 1;
        }

        var assembler = new RelicAssembler();
        var program = assembler.Program;
        assembler.Assemble(new StringReader(source));
        assembler.Finish();
        using var media = new SdlMedia("RelicSnake");
        media.Volume = 0.1f;

        NetworkMedia? network = null;
        int seed = Random.Shared.Next();
        using var cancellation = new CancellationTokenSource();
        if(server)
        {
            var listener = new Server(endPoint!);
            _ = Task.Run(listener.Run);
            Console.WriteLine($"Waiting for {players - 1} peers on {endPoint}");
            listener.WaitForPeers(players - 1).GetAwaiter().GetResult();
            seed = listener.Seed;
            network = new ServerMedia(media, media, media, listener);
        }
        else if(client)
        {
            var connection = Client.Connect(endPoint!).GetAwaiter().GetResult();
            if(connection.PeerId >= players)
            {
                Console.Error.WriteLine($"Server assigned peer {connection.PeerId}, more than {players} players.");
                return 1;
            }
            _ = Task.Run(() => connection.Run(cancellation.Token));
            // The server frames synchronize
            media.Synchronized = false;
            seed = connection.Seed;
            network = new ClientMedia(media, media, media, connection);
        }

        var fiber = new Fiber(program.EntryPoint!) {
            GraphicsSystem = network ?? media as IGraphicsSystem,
            InputSystem = network ?? media as IInputSystem,
            AudioSystem = network ?? media as IAudioSystem,
            // Saving only alone
            StorageSystem = network is null ? media : null,
            AppId = GameId
        };
        fiber.RandomSeed = unchecked((ulong)seed);
        fiber.ResourceSystem = new ResourceDictionary(fiber) {
            ["music/entertainer"] = new ByteStreamResource(EmbeddedResource("entertainer.bin"))
        };
        while(!media.IsClosed && network is not { IsClosed: true })
        {
            fiber.Run();
        }
        cancellation.Cancel();
        return 0;
    }
}
