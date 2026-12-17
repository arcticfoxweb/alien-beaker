/* scripts/win64_entry.c -- Minimal zero-CRT Win64 PE entry trampoline for Alien daemons.
 *
 * Windows PE32+ invokes the raw entry point with RCX = PEB* and RDX = NULL, whereas Alien's
 * compiled `main(int argc, char **argv)` expects standard C `(argc, argv)` arguments and
 * returns an exit code. Passing `/entry:_alien_win_entry` ensures clean stack alignment,
 * valid `argc/argv` pointers for `rt_init_main_tc`, and deterministic `ExitProcess(rc)`.
 */
extern int main(int argc, char **argv);
extern void ExitProcess(unsigned int uExitCode);

void _alien_win_entry(void) {
    static char prog_name[] = "alien-browser.exe";
    static char *argv[2] = { prog_name, (char *)0 };
    int rc = main(1, argv);
    ExitProcess((unsigned int)rc);
}
