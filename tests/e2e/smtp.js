// A mail server for the walk: takes every mail of the app and hands it out again. It listens only on this computer and sends nothing on.
'use strict';
const net = require('net');

const quoted = text => Buffer.from(text.replace(/=\r?\n/g, '').replace(/=([0-9A-F]{2})/g, (_, hex) => String.fromCharCode(parseInt(hex, 16))), 'latin1').toString('utf8');

/** The plain text of a mail with several parts. */
function plain(mail) {
  const mark = /boundary="?([^";\r\n]+)/.exec(mail)[1];
  const part = mail.split(`--${mark}`).find(one => /content-type: text\/plain/i.test(one));
  const gap = part.search(/\r?\n\r?\n/);
  const [head, body] = [part.slice(0, gap), part.slice(gap).trim()];
  if (/encoding: base64/i.test(head)) return Buffer.from(body, 'base64').toString('utf8');
  return /encoding: quoted-printable/i.test(head) ? quoted(body) : Buffer.from(body, 'latin1').toString('utf8');
}

/** Starts it on a free port. `next(address)` waits for the next mail to somebody and gives its text, `refuse(address, answer)` lets it say no. */
async function smtp() {
  const mails = [];
  const refused = new Map();
  const sockets = new Set();
  const server = net.createServer(socket => {
    sockets.add(socket.setEncoding('latin1'));
    let [held, to, body] = ['', [], null];
    const say = line => socket.write(line + '\r\n');
    const hear = line => {
      if (body !== null) {
        if (line !== '.') { body.push(line.replace(/^\.\./, '.')); return; }
        mails.push({ to, text: plain(body.join('\r\n')) });
        [to, body] = [[], null];
        say('250 taken');
      } else if (/^EHLO/i.test(line)) { say('250-walk'); say('250 AUTH PLAIN');
      } else if (/^AUTH/i.test(line)) { say('235 welcome');
      } else if (/^RCPT/i.test(line)) { to.push(/<(.*)>/.exec(line)[1].toLowerCase()); say(refused.get(to.at(-1)) ?? '250 ok');
      } else if (/^DATA/i.test(line)) { body = []; say('354 go on');
      } else if (/^QUIT/i.test(line)) { say('221 bye'); socket.end();
      } else say('250 ok');
    };
    socket.on('data', data => {
      const lines = (held + data).split('\r\n');
      held = lines.pop();
      lines.forEach(hear);
    }).on('close', () => sockets.delete(socket)).on('error', () => socket.destroy());
    say('220 walk');
  });
  await new Promise(ready => server.listen(0, '127.0.0.1', ready));

  return {
    port: server.address().port,
    refuse: (address, answer) => refused.set(address, answer),
    async next(address) {
      for (let i = 0; i < 150; i++) {
        const found = mails.findIndex(mail => mail.to.includes(address.toLowerCase()));
        if (found >= 0) return mails.splice(found, 1)[0].text;
        await new Promise(later => setTimeout(later, 100));
      }
      throw new Error(`no mail to ${address}`);
    },
    close() {
      sockets.forEach(socket => socket.destroy());
      server.close();
    },
  };
}

module.exports = { smtp };
