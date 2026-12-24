# How two computers running Bridge talk to each other

This is what Bridge 0.0.8 (and Kopru 3.5 before it) already does on people's computers. It must stay exactly like this: an
updated Bridge always has to work with one that hasn't been updated yet. Both versions compile the same code for it
(`src\Link.cs`, `src\ClipSync.cs`, `src\Files.cs`).

There are four separate ways, each between the user's own computers only:

| What | How | Where in the code |
|---|---|---|
| Pairing (once per computer) | Sunshine's settings page, https, port 47990 | `Sys.Pair`, `Sys.Api` |
| Picture, sound, keyboard, gamepad | Moonlight to Sunshine, ports 47989 and others | `Sys.Stream`, `Sys.StreamArgs` |
| Clipboard, file requests, screens, speed | Bridge's own port, TCP 47970, over Tailscale | `ClipSync` |
| Files | Tailscale's own file sending (Taildrop) | `Files.Send` |

## Names that never change

Sunshine user `kopru`, TCP port `47970`, firewall rule `Kopru Pano`. They come from Kopru and stay Turkish on purpose.

## Pairing

1. `GET https://<computer>:47990/api/pin` with HTTP Basic (`kopru` + that computer's Bridge password). The certificate is
   Sunshine's own, so it isn't checked. 401 = wrong password, 403 = Sunshine doesn't allow this network.
2. Moonlight is started with `pair <computer> --pin <4 digits>`; the digits are random.
3. If the answer to step 1 had a `pairings` list, it is asked for again until a new entry shows up, then
   `POST /api/pin` with `{"pairing_id": "...", "pin": "1234", "name": "<this computer>"}`. An older Sunshine has no list: then
   `{"pin": "1234", "name": "..."}` every 0.8 s. `"status": true` = done. 45 s at most.

Sent as `application/json`, without `Origin` or `Referer` (Sunshine would ask for a token then). The password goes only to that
computer and is not stored.

## Bridge's port (TCP 47970)

- A computer listens only on its Tailscale address and answers only Tailscale addresses (100.64.0.0/10). Tailscale does the
  encryption and lets in only the user's own devices.
- One question per connection, then it is closed. Timeouts: 2 s to connect, 5 s to read or write.
- `string` = length in bytes (7-bit encoded, as .NET's `BinaryWriter`) + UTF-8. `int`, `uint` = 4 bytes, little-endian.
  `bool` = 1 byte. `text` = `int` length in bytes + UTF-8, at most 2 MB; a longer one is sent as length 0.

| Question | Then | Answer | Meaning |
|---|---|---|---|
| `PUT` | text | `OK` or `ERR` | Put this text on your clipboard. `ERR`: it was locked, try again. |
| `GET` | | text | What text is on your clipboard? Closed without an answer: locked, ask again. |
| `SYNC` | string name, int idle seconds | uint counter | Since 0.0.8, once a second during a stream: who is connected and for how long nothing was done. The counter changes when something was copied there; only then `GET` follows. |
| `PICK` | string name | `OK` | Open your file window; send me what the user picks. |
| `GOT` | string name, int count, count × string | `OK` | The files you asked for have been sent. At most 1000 names. |
| `SCREENS` | | int count, count × (int number, int width, int height, bool main), since 0.0.10 also int shown | Which screens do you have? `shown` = the number of the one in the picture right now, 0 = not known. Before 0.0.10 the connection is closed instead. |
| `SCREEN` | int number | `OK` or `ERR` | Make this one the main screen while the stream runs. Sunshine stays with the old one until a new stream starts, so the asking side then opens the picture again. The original main screen comes back once nobody has been connected for 30 s (before 0.0.10: at once). |
| `SPEED` | | as many random bytes as fit into 1.5 s | Speed test, in the direction the picture travels. The first 300 ms aren't counted. |

**Older versions:** anything unknown is answered by closing the connection. Before 0.0.8 there was no `SYNC`: when it is closed
without an answer (or reset), the text itself is asked for with `GET` every third time and compared. New questions have to be
added the same way: the other side may not know them.

**Text** has Windows line ends (`\r\n`) on the way. A Mac turns its own into them before sending and back after receiving.

## Files

Each file is piped into `tailscale file cp --name <name> - <address>:`; a folder goes as one `.zip`. Tailscale puts it into
Downloads on the other side.

## The Mac version

A Mac only connects *to* other computers. So it asks all of the questions above, but answers only `GOT`, and it listens only
while it waits for files the user asked for ("Receive files"), only from that computer, once per request. Everything else is closed
without an answer.

## Tests

`Mac\MacTests.cs` checks every question byte by byte against this page. `Tests\Mac` (local) builds the released Windows sources
and lets the Mac version talk to them on this PC's loopback addresses, also to 0.0.7, which has no `SYNC`.
