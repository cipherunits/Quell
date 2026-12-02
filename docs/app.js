(function () {
  "use strict";

  const REPO = "cipherunits/Quell";
  const RELEASES_API = `https://api.github.com/repos/${REPO}/releases`;
  const RELEASES_PAGE = `https://github.com/${REPO}/releases`;

  // 1. Interactive showcase tabs
  const tabButtons = document.querySelectorAll(".tab-btn[data-preview]");
  const panes = document.querySelectorAll(".preview-pane[data-pane]");

  tabButtons.forEach((btn) => {
    btn.addEventListener("click", () => {
      const target = btn.getAttribute("data-preview");
      tabButtons.forEach((b) => {
        const active = b === btn;
        b.classList.toggle("active", active);
        b.setAttribute("aria-selected", active ? "true" : "false");
      });
      panes.forEach((pane) => {
        pane.classList.toggle("active", pane.getAttribute("data-pane") === target);
      });
    });
  });

  // 2. Detect user OS to highlight recommended download card
  function detectOS() {
    const ua = (navigator.userAgent || "").toLowerCase();
    const platform = (navigator.platform || "").toLowerCase();
    if (ua.includes("win") || platform.includes("win")) return "windows";
    if (ua.includes("mac") || platform.includes("mac")) return "macos";
    if (ua.includes("linux") || platform.includes("linux")) return "linux";
    return "windows";
  }

  const detectedOS = detectOS();
  const osCard = document.querySelector(`.download-card[data-os="${detectedOS}"]`);
  if (osCard) {
    osCard.classList.add("is-recommended");
    const tag = osCard.querySelector(".recommended-tag");
    if (tag) tag.hidden = false;
  }

  const heroDownloadLabel = document.getElementById("hero-download-label");
  if (heroDownloadLabel) {
    const labels = {
      windows: "Download for Windows",
      macos: "Download for macOS",
      linux: "Download for Linux",
    };
    heroDownloadLabel.textContent = labels[detectedOS] || "Download Quell";
  }

  // 3. Copy CLI snippet
  const copyBtn = document.getElementById("copy-cli-btn");
  const cliSnippet = document.getElementById("cli-snippet");
  if (copyBtn && cliSnippet) {
    copyBtn.addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(cliSnippet.textContent || "");
        copyBtn.textContent = "Copied!";
        setTimeout(() => {
          copyBtn.textContent = "Copy";
        }, 1800);
      } catch {
        copyBtn.textContent = "Copy failed";
      }
    });
  }

  // 4. Populate download buttons dynamically from GitHub Releases
  function formatBytes(bytes) {
    if (!bytes || bytes <= 0) return "";
    const mb = bytes / (1024 * 1024);
    return `${mb.toFixed(1)} MB`;
  }

  function makeAssetButton(label, url, sizeBytes, isPrimary) {
    const a = document.createElement("a");
    a.href = url;
    a.target = "_blank";
    a.rel = "noopener noreferrer";
    a.className = isPrimary ? "btn btn-primary btn-block" : "btn btn-secondary btn-block";
    const sizeText = formatBytes(sizeBytes);
    a.textContent = sizeText ? `${label} (${sizeText})` : label;
    return a;
  }

  function pickAsset(assets, matcher) {
    return assets.find((a) => matcher(a.name.toLowerCase()));
  }

  function renderReleaseAssets(release) {
    const assets = Array.isArray(release.assets) ? release.assets : [];
    const tag = release.tag_name || "v1.0.0-beta";
    const isPre = Boolean(release.prerelease) || tag.includes("-");

    const navBadge = document.getElementById("nav-version-badge");
    const heroPill = document.getElementById("hero-release-pill");
    const badge = document.getElementById("active-release-badge");
    const title = document.getElementById("active-release-title");
    const dateEl = document.getElementById("active-release-date");
    const allLink = document.getElementById("all-releases-link");

    if (navBadge) navBadge.textContent = tag;
    if (heroPill) {
      heroPill.textContent = `${isPre ? "Beta Release" : "Latest Release"} ${tag} \u2022 .NET 10 + Avalonia UI`;
    }
    if (badge) badge.textContent = isPre ? "Beta Release" : "Stable Release";
    if (title) title.textContent = release.name || `Quell ${tag}`;
    if (dateEl && release.published_at) {
      const formatted = new Date(release.published_at).toLocaleDateString("en-US", {
        year: "numeric",
        month: "short",
        day: "numeric",
      });
      dateEl.textContent = `Published ${formatted}`;
    }
    if (allLink && release.html_url) {
      allLink.href = release.html_url;
    }

    if (assets.length === 0) return;

    // Windows
    const winBox = document.getElementById("downloads-windows");
    const winExe = pickAsset(assets, (n) => n.endsWith(".exe"));
    const winZip = pickAsset(assets, (n) => n.includes("win") && n.endsWith(".zip"));
    if (winBox && (winExe || winZip)) {
      winBox.innerHTML = "";
      if (winExe) winBox.appendChild(makeAssetButton("Windows Installer (.exe)", winExe.browser_download_url, winExe.size, true));
      if (winZip) winBox.appendChild(makeAssetButton("Portable Archive (.zip)", winZip.browser_download_url, winZip.size, !winExe));
    }

    // macOS
    const macBox = document.getElementById("downloads-macos");
    const macArmDmg = pickAsset(assets, (n) => n.includes("arm64") && n.endsWith(".dmg"));
    const macX64Dmg = pickAsset(assets, (n) => n.includes("x64") && !n.includes("win") && n.endsWith(".dmg"));
    const macAnyZip = pickAsset(assets, (n) => n.includes("osx") && n.endsWith(".zip"));
    if (macBox && (macArmDmg || macX64Dmg || macAnyZip)) {
      macBox.innerHTML = "";
      if (macArmDmg) macBox.appendChild(makeAssetButton("Apple Silicon (.dmg)", macArmDmg.browser_download_url, macArmDmg.size, true));
      if (macX64Dmg) macBox.appendChild(makeAssetButton("Intel x64 (.dmg)", macX64Dmg.browser_download_url, macX64Dmg.size, !macArmDmg));
      if (!macArmDmg && !macX64Dmg && macAnyZip) {
        macBox.appendChild(makeAssetButton("macOS App Bundle (.zip)", macAnyZip.browser_download_url, macAnyZip.size, true));
      }
    }

    // Linux
    const linuxBox = document.getElementById("downloads-linux");
    const linuxDeb = pickAsset(assets, (n) => n.endsWith(".deb"));
    const linuxArch = pickAsset(assets, (n) => n.endsWith(".pkg.tar.zst"));
    const linuxTar = pickAsset(assets, (n) => n.includes("linux") && n.endsWith(".tar.gz"));
    if (linuxBox && (linuxDeb || linuxArch || linuxTar)) {
      linuxBox.innerHTML = "";
      if (linuxDeb) linuxBox.appendChild(makeAssetButton("Debian / Ubuntu (.deb)", linuxDeb.browser_download_url, linuxDeb.size, true));
      if (linuxArch) linuxBox.appendChild(makeAssetButton("Arch Linux (.pkg.tar.zst)", linuxArch.browser_download_url, linuxArch.size, !linuxDeb));
      if (linuxTar) linuxBox.appendChild(makeAssetButton("Portable Archive (.tar.gz)", linuxTar.browser_download_url, linuxTar.size, !linuxDeb && !linuxArch));
    }
  }

  async function loadLatestRelease() {
    const dateEl = document.getElementById("active-release-date");
    try {
      const res = await fetch(RELEASES_API, {
        headers: { Accept: "application/vnd.github.v3+json" },
      });
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const releases = await res.json();
      if (!Array.isArray(releases)) throw new Error("Unexpected response");

      const published = releases.filter((r) => !r.draft);
      // Prefer release that actually has downloadable assets, else newest published release
      const withAssets = published.find((r) => Array.isArray(r.assets) && r.assets.length > 0);
      const chosen = withAssets || published[0];

      if (chosen) {
        renderReleaseAssets(chosen);
      } else if (dateEl) {
        dateEl.textContent = "Ready for first beta build — check GitHub Releases.";
      }
    } catch {
      if (dateEl) {
        dateEl.textContent = `Download directly from ${RELEASES_PAGE}`;
      }
    }
  }

  loadLatestRelease();
})();
