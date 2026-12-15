"""One dmsh_xlate process accepting batches over a JSON-lines pipe."""

import json
import queue
import subprocess
import threading


class TranslationHost:
    def __init__(self, command, creationflags):
        self.process = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.DEVNULL, encoding='utf-8', errors='replace',
                                        bufsize=1, creationflags=creationflags)
        self.replies = queue.Queue()
        self.reader = threading.Thread(target=self._read_replies, daemon=True)
        self.reader.start()

    def _read_replies(self):
        try:
            for line in self.process.stdout:
                self.replies.put(line)
        finally:
            self.replies.put(None)

    def run(self, job, work):
        self.process.stdin.write(json.dumps([job, work]) + '\n')
        self.process.stdin.flush()
        try:
            line = self.replies.get(timeout=120)
        except queue.Empty as error:
            raise TimeoutError('no reply from the .NET translator') from error
        if line is None:
            raise EOFError('the .NET translator closed its output')
        reply = json.loads(line)
        if not isinstance(reply, dict) or type(reply.get('status')) is not int or not isinstance(reply.get('stderr'), str):
            raise ValueError('invalid reply from the .NET translator')
        if reply.get('fatal'):
            raise RuntimeError(reply['stderr'].strip()[:200] or 'the .NET translator failed')
        return reply['status'], reply['stderr']

    def close(self):
        try:
            self.process.stdin.close()
        except OSError:
            pass
        try:
            self.process.wait(timeout=2)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()
        self.reader.join()
        self.process.stdout.close()
