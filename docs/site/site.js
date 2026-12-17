// WinASM65 documentation site: the parts every page shares. The page list lives
// here only, so a new page is added once.
(function () {
  const PAGES = [
    { group: 'Overview', fr: 'Présentation' },
    { href: 'index.html', title: 'WinASM65', fr: 'WinASM65' },
    { href: 'getting-started.html', title: 'Getting started', fr: 'Premiers pas' },
    { href: 'example.html', title: 'Example game', fr: 'Jeu d’exemple' },
    { group: 'Assembler', fr: 'Assembleur' },
    { href: 'assembler.html', title: 'Assembly pipeline', fr: 'Chaîne d’assemblage' },
    { href: 'syntax.html', title: 'Syntax reference', fr: 'Référence de la syntaxe' },
    { href: 'cpus.html', title: 'CPUs and emulation core', fr: 'Processeurs et cœur d’émulation' },
    { href: 'segments.html', title: 'Projects and segments', fr: 'Projets et segments' },
    { href: 'modules.html', title: 'Modules, linker, viewer', fr: 'Modules, éditeur de liens, visualiseur' },
    { href: 'targets.html', title: 'Targets and formats', fr: 'Cibles et formats' },
    { group: 'Debugging', fr: 'Débogage' },
    { href: 'monitor.html', title: 'Monitor', fr: 'Moniteur' },
    { href: 'routines.html', title: 'Routine tests and simulator', fr: 'Tests de routines et simulateur' },
    { href: 'bridges.html', title: 'Emulator bridges', fr: 'Ponts vers les émulateurs' },
    { href: 'tooling.html', title: 'Tooling: DAP and LSP', fr: 'Outillage : DAP et LSP' },
    { href: 'vscode.html', title: 'VS Code extension', fr: 'Extension VS Code' },
    { group: 'Graphics and AI', fr: 'Graphismes et IA' },
    { href: 'graphics.html', title: 'Graphics Designer', fr: 'Designer graphique' },
    { href: 'graphics-reference.html', title: 'Designer Reference', fr: 'Référence du designer' },
    { href: 'ai.html', title: 'Tools for AI assistants', fr: 'Outils pour assistants IA' },
    { group: 'Project', fr: 'Projet' },
    { href: 'testing.html', title: 'Tests and tools', fr: 'Tests et outils' }
  ];

  const here = location.pathname.split('/').pop() || 'index.html';
  // French pages live in fr/, with the same file names as the English ones.
  const french = document.documentElement.lang === 'fr';
  const T = french
    ? { onPage: 'Sur cette page', previous: 'Précédent', next: 'Suivant', theme: 'Thème', docs: 'documentation', pages: 'Pages', other: 'English', otherHref: '../' + here }
    : { onPage: 'On this page', previous: 'Previous', next: 'Next', theme: 'Theme', docs: 'documentation', pages: 'Pages', other: 'Français', otherHref: 'fr/' + here };
  function title(page) { return french && page.fr ? page.fr : (page.title || page.group); }

  // The theme: the system's, unless the reader chose one.
  function storedTheme() {
    try { return localStorage.getItem('winasm65-theme'); } catch (e) { return null; }
  }
  const theme = storedTheme();
  if (theme) document.documentElement.setAttribute('data-theme', theme);

  function toggleTheme() {
    const current = document.documentElement.getAttribute('data-theme')
      || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
    const next = current === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-theme', next);
    try { localStorage.setItem('winasm65-theme', next); } catch (e) { /* private window */ }
  }

  function siteNav(nav) {
    let html = '';
    let open = false;
    for (const page of PAGES) {
      if (page.group) {
        if (open) html += '</ul>';
        html += '<p>' + title(page) + '</p><ul>';
        open = true;
      } else {
        const current = page.href === here ? ' aria-current="page"' : '';
        html += '<li><a href="' + page.href + '"' + current + '>' + title(page) + '</a></li>';
      }
    }
    nav.innerHTML = html + (open ? '</ul>' : '');
  }

  // The page's sections, from its h2 headings, and the one being read.
  function toc(aside) {
    const headings = Array.from(document.querySelectorAll('main h2[id]'));
    if (headings.length < 2) { aside.remove(); return; }
    aside.innerHTML = '<p>' + T.onPage + '</p><ul>' + headings.map(h =>
      '<li><a href="#' + h.id + '">' + h.textContent + '</a></li>').join('') + '</ul>';
    const links = Array.from(aside.querySelectorAll('a'));
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        if (entry.isIntersecting) {
          links.forEach(a => a.classList.toggle('active', a.getAttribute('href') === '#' + entry.target.id));
        }
      }
    }, { rootMargin: '-80px 0px -70% 0px' });
    headings.forEach(h => observer.observe(h));
  }

  // Previous and next page, in the order of the navigation.
  function pager(main) {
    const pages = PAGES.filter(p => p.href);
    const index = pages.findIndex(p => p.href === here);
    if (index < 0) return;
    const prev = pages[index - 1];
    const next = pages[index + 1];
    const div = document.createElement('div');
    div.className = 'pager';
    div.innerHTML = (prev ? '<a class="card prev" href="' + prev.href + '"><small>' + T.previous + '</small>' + title(prev) + '</a>' : '<span></span>')
      + (next ? '<a class="card next" href="' + next.href + '"><small>' + T.next + '</small>' + title(next) + '</a>' : '<span></span>');
    const footer = main.querySelector('footer');
    main.insertBefore(div, footer);
  }

  document.addEventListener('DOMContentLoaded', () => {
    const top = document.createElement('div');
    top.className = 'topbar';
    top.innerHTML = '<button class="menu-toggle" type="button" aria-label="Pages">☰</button>'
      + '<a class="brand" href="index.html">WinASM<span>65</span> documentation</a>'
      + '<span class="spacer"></span><a class="lang-toggle" href="' + T.otherHref + '" hreflang="' + (french ? 'en' : 'fr') + '">' + T.other + '</a>'
      + '<button class="theme-toggle" type="button">' + T.theme + '</button>';
    document.body.insertBefore(top, document.body.firstChild);
    top.querySelector('.theme-toggle').addEventListener('click', toggleTheme);
    top.querySelector('.menu-toggle').addEventListener('click', () => document.body.classList.toggle('menu-open'));

    const nav = document.querySelector('.site-nav');
    if (nav) siteNav(nav);
    const aside = document.querySelector('.toc');
    if (aside) toc(aside);
    const main = document.querySelector('main');
    if (main) pager(main);
  });
})();
