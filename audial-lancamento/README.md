# Vídeo de lançamento do Audial

Motion graphics de 1:29 (1080p, 60 fps) que apresenta o Audial no Windows e no Android. Cada quadro é desenhado
em código (canvas) e renderizado no Chrome sem janela pela engine do [Animation Studio](engine/LICENSE) (MIT).
A versão leve (720p, 30 fps) é a `site-astro/public/video/audial.mp4`.

- `score.js`: os tempos. Cada cena é um parágrafo da locução; os cortes caem nas batidas da música, o
  "chegou no Android!" e o "Audial!" caem nos dois drops dela, e cada animação cai numa palavra medida.
- `film.js`: as 17 cenas e as transições. `song.js`: a mixagem (música de fundo, efeitos e locução).
- `narracao/roteiro.txt`: o texto da locução (com as tags do ElevenLabs).

## Arquivos que não vão para o git

- `assets/musica.m4a`: a música (gerada no Suno, "Euphoric Festival Anthem (2)").
- `narracao/completa.mp3`: a locução inteira (ElevenLabs, voz Jessica).

## Refazer

Precisa de Node 22+, ffmpeg e Chrome. No Windows, use `CHROME_PATH="C:/Program Files/Google/Chrome/Application/chrome.exe"`.

```bash
node engine/render.js analyze assets/musica.m4a      # só se trocar a música -> beats.js (ajuste DROP_A/DROP_B em score.js)
powershell -File narracao/ref.ps1 -Dir narracao      # voz de referência com o tempo de cada palavra (Windows)
node tools/alinhar.js                                # corta a locução por parágrafo e mede cada palavra
node tools/narracao.js                               # -> narracao.js
node song.js                                         # -> out/music.wav
node engine/render.js video && node engine/render.js mux   # -> out/audial-lancamento.mp4 (uns 10 min)
```

Versão do site (720p, 30 fps, ~10 MB):

```bash
ffmpeg -i out/audial-lancamento.mp4 -vf "fps=30,scale=1280:720:flags=lanczos" -c:v libx264 -preset slower -b:v 820k -pass 1 -an -f mp4 NUL
ffmpeg -i out/audial-lancamento.mp4 -vf "fps=30,scale=1280:720:flags=lanczos" -c:v libx264 -preset slower -b:v 820k -maxrate 2000k -bufsize 4000k -pass 2 -profile:v high -pix_fmt yuv420p -c:a aac -b:a 112k -movflags +faststart ../site-astro/public/video/audial.mp4
```
