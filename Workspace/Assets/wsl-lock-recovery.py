import base64
import ctypes
import errno
import os
import pwd
import signal
import stat
import sys
import time
import uuid

# This helper is started as root only so /proc can be inspected across users.
# All repository and backup operations run as the distribution's default user.
uid = int(sys.argv[1])
account = pwd.getpwuid(uid)
os.setgroups(os.getgrouplist(account.pw_name, account.pw_gid))
os.setegid(account.pw_gid)
os.seteuid(uid)
backup_override = sys.argv[2]
paths = sys.argv[3:]


def interrupted(signum, _frame):
    raise InterruptedError('Recovery interrupted by signal ' + str(signum))


for sig in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP):
    signal.signal(sig, interrupted)


def blocked(message):
    print(message, file=sys.stderr)
    sys.exit(1)


def check_processes(target):
    os.seteuid(0)
    try:
        for pid in os.listdir('/proc'):
            if not pid.isdecimal() or int(pid) == os.getpid():
                continue
            base = '/proc/' + pid
            try:
                with open(base + '/comm', encoding='utf-8') as f:
                    name = f.read().strip()
                if name == 'git' or name.startswith('git-') or name == 'git.exe':
                    blocked('A Git process is active in WSL (PID ' + pid + ').')
                for fd in os.listdir(base + '/fd'):
                    try:
                        item = os.stat(base + '/fd/' + fd)
                        if (item.st_dev, item.st_ino) == (target.st_dev, target.st_ino):
                            blocked('The lock is open in WSL process ' + pid + '.')
                    except FileNotFoundError:
                        continue
            except ProcessLookupError:
                continue
            except FileNotFoundError:
                if not os.path.exists(base):
                    continue
                # Processes without file descriptors, such as kernel threads.
                if not os.path.exists(base + '/fd'):
                    continue
                blocked('A WSL process could not be inspected: ' + pid)
            except PermissionError:
                blocked('A WSL process could not be inspected: ' + pid)
    finally:
        os.seteuid(uid)


def signature(value):
    return (value.st_dev, value.st_ino, value.st_size, value.st_mtime_ns, value.st_ctime_ns)


def recover(path):
    try:
        fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except FileNotFoundError:
        return
    except OSError as ex:
        blocked('Cannot safely open lock ' + path + ': ' + str(ex))
    try:
        before = os.fstat(fd)
        if not stat.S_ISREG(before.st_mode) or before.st_nlink != 1:
            blocked('Lock is not a regular, single-link file: ' + path)
        if time.time_ns() - before.st_mtime_ns < 30_000_000_000:
            blocked('Lock was modified recently: ' + path)
        check_processes(before)
        backup_dir = (os.path.join(account.pw_dir, '.local', 'state', 'GitWorkspace', 'recovered-git-locks')
                      if backup_override == '-' else backup_override)
        os.makedirs(backup_dir, mode=0o700, exist_ok=True)
        backup = os.path.join(backup_dir, os.path.basename(path) + '.' + uuid.uuid4().hex + '.bak')
        with os.fdopen(os.open(backup, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600), 'wb') as out:
            while True:
                chunk = os.read(fd, 65536)
                if not chunk:
                    break
                out.write(chunk)
            out.flush()
            os.fsync(out.fileno())
        backup_dir_fd = os.open(backup_dir, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(backup_dir_fd)
        finally:
            os.close(backup_dir_fd)
        if signature(os.fstat(fd)) != signature(before):
            blocked('Lock changed while being backed up: ' + path + '; backup: ' + backup)
        check_processes(before)
        try:
            current = os.lstat(path)
        except FileNotFoundError:
            blocked('Lock disappeared during recovery: ' + path + '; backup: ' + backup)
        if signature(current) != signature(before):
            blocked('Lock was replaced during recovery: ' + path + '; backup: ' + backup)
        # Exchange with a private sentinel so another Git cannot acquire this lock
        # between checking its identity and removing the quarantined inode.
        sentinel = os.path.join(os.path.dirname(path), '.gitworkspace-lock-' + uuid.uuid4().hex)
        sentinel_fd = os.open(sentinel, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600)
        sentinel_stat = os.fstat(sentinel_fd)
        os.close(sentinel_fd)
        libc = ctypes.CDLL(None, use_errno=True)
        renameat2 = getattr(libc, 'renameat2', None)
        if renameat2 is None:
            os.unlink(sentinel)
            blocked('Atomic lock exchange is unavailable: ' + path + '; backup: ' + backup)
        renameat2.argtypes = [ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_uint]
        def exchange():
            if renameat2(-100, os.fsencode(path), -100, os.fsencode(sentinel), 2) != 0:
                error = ctypes.get_errno()
                raise OSError(error, os.strerror(error))
        try:
            exchange()
        except OSError as ex:
            os.unlink(sentinel)
            if ex.errno in (errno.EINVAL, errno.ENOSYS, errno.EOPNOTSUPP, errno.EXDEV):
                print('This filesystem does not support atomic lock exchange; the lock was left intact: ' + path + '; backup: ' + backup, file=sys.stderr)
                print('WSL_FALLBACK:' + base64.b64encode(os.fsencode(path)).decode('ascii'), flush=True)
                sys.exit(42)
            blocked('Atomic lock exchange failed: ' + str(ex) + '; backup: ' + backup)
        committed = False
        try:
            moved = os.lstat(sentinel)
            if (moved.st_dev, moved.st_ino) != (before.st_dev, before.st_ino) or (os.fstat(fd).st_size, os.fstat(fd).st_mtime_ns) != (before.st_size, before.st_mtime_ns):
                blocked('Lock changed during atomic exchange: ' + path + '; backup: ' + backup)
            # Recheck after the exchange, while the sentinel still blocks new Git owners.
            check_processes(before)
            placeholder = os.lstat(path)
            if (placeholder.st_dev, placeholder.st_ino) != (sentinel_stat.st_dev, sentinel_stat.st_ino):
                blocked('Lock placeholder changed: ' + path + '; backup: ' + backup)
            os.unlink(sentinel)
            committed = True
            os.unlink(path)
        finally:
            if not committed:
                # Restore only if the placeholder has not been changed by another actor.
                try:
                    placeholder = os.lstat(path)
                    if (placeholder.st_dev, placeholder.st_ino) == (sentinel_stat.st_dev, sentinel_stat.st_ino):
                        exchange()
                        os.unlink(sentinel)
                except OSError:
                    pass
        print('Recovered abandoned Git lock ' + path + '; backup: ' + backup, flush=True)
    finally:
        os.close(fd)


try:
    if backup_override == '@scan':
        if len(paths) != 1:
            blocked('Invalid WSL lock inspection request.')
        item = os.lstat(paths[0])
        if not stat.S_ISREG(item.st_mode) or item.st_nlink != 1:
            blocked('Lock is not a regular, single-link file: ' + paths[0])
        if time.time_ns() - item.st_mtime_ns < 30_000_000_000:
            blocked('Lock was modified recently: ' + paths[0])
        check_processes(item)
        sys.exit(0)
    for path in paths[:-1]:
        recover(path)
    refs = paths[-1]
    if os.path.isdir(refs) and not os.path.islink(refs):
        for parent, dirs, files in os.walk(refs, followlinks=False, onerror=lambda error: blocked(str(error))):
            dirs[:] = [d for d in dirs if not os.path.islink(os.path.join(parent, d))]
            for name in files:
                if name.endswith('.lock'):
                    recover(os.path.join(parent, name))
except (OSError, ValueError, KeyError) as ex:
    blocked('WSL lock recovery could not verify safety: ' + str(ex))
