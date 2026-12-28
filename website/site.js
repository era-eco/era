// ERA website: scroll reveal + Oracle-style OS-aware Download Center.
// Set ERA_RELEASE_BASE_URL to the public CDN / GitHub Releases base URL (for example
// "https://github.com/era-eco/era/releases/download/v1.0.0") once public binaries go live.
(function () {
  var ERA_RELEASE_BASE_URL = "";

  var items = document.querySelectorAll('.reveal, .reveal-group');
  if (!('IntersectionObserver' in window)) {
    for (var i = 0; i < items.length; i++) { items[i].classList.add('in'); }
  } else {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (e) {
        if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); }
      });
    }, { rootMargin: '0px 0px -8% 0px', threshold: 0.08 });
    for (var j = 0; j < items.length; j++) { io.observe(items[j]); }
  }

  var panel = document.getElementById('era-download-center');
  if (!panel) { return; }

  var platforms = {
    windows: {
      badge: 'Recommended for Windows (64-bit)',
      title: 'ERA Development Kit 0.3.0 for Windows',
      desc: 'Single-file graphical setup wizard. Automatically configures User PATH and ERA_EDK_DIR, adds the ERA UDE desktop shortcut, optionally installs the VS Code extension, and registers clean one-click Uninstall in Windows Settings.',
      file: 'era-0.3.0-windows-x64-setup.exe',
      portable: 'era-0.3.0-win-x64.zip',
      size: '~24 MB Setup (.exe) / 36.5 MB Portable (.zip)',
      runtime: 'Managed EVM (.NET 10 self-contained) + Local UDE Desktop',
      btnLabel: 'Download ERA Setup for Windows (.exe)',
      uninstall: 'Windows Settings -> Apps -> Installed Apps -> ERA Development Kit (EDK) -> Uninstall'
    },
    macos: {
      badge: 'Recommended for macOS (Apple Silicon)',
      title: 'ERA Development Kit 0.3.0 for macOS',
      desc: 'Single-file macOS Installer Package (.pkg) for Apple Silicon (M1/M2/M3/M4). Installs to /usr/local/era, registers /etc/paths.d/era automatically for all terminals and VS Code, and bundles native C11 era-c + offline OpenBLAS num.numpy.',
      file: 'era-0.3.0-macos-arm64.pkg',
      portable: 'era-0.3.0-osx-arm64.tar.gz',
      size: '~46.6 MB Installer (.pkg / .tar.gz)',
      runtime: 'Native C11 VM (era-c) + Generational GC + Offline OpenBLAS',
      btnLabel: 'Download ERA Installer for macOS (.pkg)',
      uninstall: 'Run /usr/local/era/uninstall-pkg.sh (or ~/.era/uninstall.sh for portable)'
    },
    linux: {
      badge: 'Recommended for Linux (x86_64)',
      title: 'ERA Development Kit 0.3.0 for Linux',
      desc: 'Single-file Debian/Ubuntu package (.deb) and universal portable bundle. Places era, erac, and era-lsp directly on /usr/bin, and includes the native C11 runtime + offline OpenBLAS/LAPACKE num.numpy.',
      file: 'era-0.3.0-linux-amd64.deb',
      portable: 'era-0.3.0-linux-x64.tar.gz',
      size: '~51.3 MB Package (.deb / .tar.gz)',
      runtime: 'Native C11 VM (era-c) + Generational GC + Offline OpenBLAS',
      btnLabel: 'Download ERA Package for Linux (.deb)',
      uninstall: 'sudo apt remove era-edk (or ~/.era/uninstall.sh for portable)'
    }
  };

  var tabs = panel.querySelectorAll('[data-os-tab]');
  var elBadge = document.getElementById('dl-os-badge');
  var elTitle = document.getElementById('dl-os-title');
  var elDesc = document.getElementById('dl-os-desc');
  var elFile = document.getElementById('dl-os-file');
  var elSize = document.getElementById('dl-os-size');
  var elRuntime = document.getElementById('dl-os-runtime');
  var elUninstall = document.getElementById('dl-os-uninstall');
  var elBtn = document.getElementById('dl-primary-btn');
  var elPortable = document.getElementById('dl-portable-link');
  var elNotice = document.getElementById('dl-trial-notice');
  var elReqLink = document.getElementById('dl-request-mailto');
  var currentOs = 'windows';

  function selectOs(osKey) {
    if (!platforms[osKey]) { osKey = 'windows'; }
    currentOs = osKey;
    var p = platforms[osKey];
    for (var k = 0; k < tabs.length; k++) {
      var active = tabs[k].getAttribute('data-os-tab') === osKey;
      tabs[k].setAttribute('aria-selected', active ? 'true' : 'false');
    }
    if (elBadge) { elBadge.textContent = p.badge; }
    if (elTitle) { elTitle.textContent = p.title; }
    if (elDesc) { elDesc.textContent = p.desc; }
    if (elFile) { elFile.textContent = p.file; }
    if (elSize) { elSize.textContent = p.size; }
    if (elRuntime) { elRuntime.textContent = p.runtime; }
    if (elUninstall) { elUninstall.textContent = p.uninstall; }
    if (elBtn) {
      elBtn.textContent = p.btnLabel;
      elBtn.setAttribute('href', ERA_RELEASE_BASE_URL ? (ERA_RELEASE_BASE_URL + '/' + p.file) : '#private-trial-access');
    }
    if (elPortable) {
      elPortable.textContent = 'Portable archive: ' + p.portable;
      elPortable.setAttribute('href', ERA_RELEASE_BASE_URL ? (ERA_RELEASE_BASE_URL + '/' + p.portable) : '#all-platforms');
    }
    if (elReqLink) {
      var subj = encodeURIComponent('ERA 0.3.0 Installer Request (' + p.file + ')');
      var body = encodeURIComponent('Hello AISDOP team,\n\nPlease share the ERA 0.3.0 installer (' + p.file + ') for private beta testing.\n');
      elReqLink.setAttribute('href', 'mailto:aimat.aisdop@gmail.com?subject=' + subj + '&body=' + body);
    }
  }

  for (var t = 0; t < tabs.length; t++) {
    tabs[t].addEventListener('click', function () {
      if (elNotice) { elNotice.classList.remove('open'); }
      selectOs(this.getAttribute('data-os-tab'));
    });
  }

  var triggerLinks = document.querySelectorAll('[data-dl-trigger]');
  for (var m = 0; m < triggerLinks.length; m++) {
    triggerLinks[m].addEventListener('click', function (ev) {
      if (!ERA_RELEASE_BASE_URL) {
        ev.preventDefault();
        var targetFile = this.getAttribute('data-dl-file') || platforms[currentOs].file;
        if (elNotice) {
          elNotice.classList.add('open');
          var fileSpan = document.getElementById('dl-requested-file');
          if (fileSpan) { fileSpan.textContent = targetFile; }
          if (elReqLink) {
            var s = encodeURIComponent('ERA 0.3.0 Installer Request (' + targetFile + ')');
            elReqLink.setAttribute('href', 'mailto:aimat.aisdop@gmail.com?subject=' + s);
          }
          elNotice.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        }
      }
    });
  }

  var ua = (navigator.userAgent || navigator.platform || '').toLowerCase();
  if (ua.indexOf('mac') !== -1) {
    selectOs('macos');
  } else if (ua.indexOf('linux') !== -1 && ua.indexOf('android') === -1) {
    selectOs('linux');
  } else {
    selectOs('windows');
  }
})();
