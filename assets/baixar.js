// /baixar: before the launch (1 December 2026, Brasília) it goes to the countdown; after, it starts the download.
// release.js checks first (up to 2.5 s) whether the installer is published: if not, the link goes to the releases page.
(function () {
  var en = /^en/i.test(document.documentElement.lang);
  if (Date.now() < Date.parse("2026-12-01T00:00:00-03:00") && !/[?&]lancado\b/.test(location.search)) {
    location.replace(en ? "/en/#download" : "/#baixar");
    return;
  }
  var wait = new Promise(function (r) { setTimeout(r, 2500); });
  Promise.race([window.audialRelease || Promise.resolve(), wait]).then(function () {
    if (document.documentElement.classList.contains("sem-release")) {
      document.querySelector(".join-card h1").textContent = en ? "The version is still being published" : "A versão ainda está sendo publicada";
      document.querySelector(".join-card p").textContent = en
        ? "The installer will show up shortly on Audial's releases page on GitHub. Try again in a few minutes."
        : "O instalador vai aparecer em instantes na página de versões do Audial no GitHub. Tente de novo em alguns minutos.";
      document.getElementById("dlLink").textContent = en ? "See the releases on GitHub" : "Ver as versões no GitHub";
      return;
    }
    location.href = document.getElementById("dlLink").href;
  });
})();
