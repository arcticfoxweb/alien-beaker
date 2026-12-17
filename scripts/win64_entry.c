/* scripts/win64_entry.c -- Minimal zero-CRT Win64 PE entry trampoline with real Win32 argv parsing.
 *
 * Windows PE32+ invokes the raw entry point with RCX = PEB* and RDX = NULL, whereas Alien's
 * compiled `main(int argc, char **argv)` expects standard C `(argc, argv)` arguments and
 * returns an exit code. This stub parses `GetCommandLineA()` into a clean argv array (supporting
 * quoted paths/args), invokes `main(argc, argv)`, and terminates deterministically via `ExitProcess`.
 */
extern int main(int argc, char **argv);
extern const char *GetCommandLineA(void);
extern void ExitProcess(unsigned int uExitCode);

static char g_argbuf[32768];
static char *g_argv[256];

static int parse_win_cmdline(const char *cmd) {
    int argc = 0;
    int out = 0;
    const char *p = cmd;
    if (!p) {
        g_argv[0] = "alien-browser.exe";
        g_argv[1] = (char *)0;
        return 1;
    }

    while (*p && argc < 254) {
        while (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n') p++;
        if (!*p) break;

        g_argv[argc++] = &g_argbuf[out];
        int in_quote = 0;
        while (*p) {
            if (!in_quote && (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n')) {
                break;
            }
            if (*p == '\\' && p[1] == '"') {
                if (out < (int)sizeof(g_argbuf) - 2) g_argbuf[out++] = '"';
                p += 2;
                continue;
            }
            if (*p == '"') {
                in_quote = !in_quote;
                p++;
                continue;
            }
            if (out < (int)sizeof(g_argbuf) - 2) g_argbuf[out++] = *p;
            p++;
        }
        if (out < (int)sizeof(g_argbuf) - 1) g_argbuf[out++] = '\0';
    }

    if (argc == 0) {
        g_argv[0] = "alien-browser.exe";
        argc = 1;
    }
    g_argv[argc] = (char *)0;
    return argc;
}

void _alien_win_entry(void) {
    int argc = parse_win_cmdline(GetCommandLineA());
    int rc = main(argc, g_argv);
    ExitProcess((unsigned int)rc);
}
