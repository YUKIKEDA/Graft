// User documentation site. Pages live in ../docs/guide as plain CommonMark so they render cleanly on GitHub too.
// Set GRAFT_SITE_FOR_FILES=1 to build the hash-routed offline copy packaged as graft-docs-<version>.zip.
const forFiles = process.env.GRAFT_SITE_FOR_FILES === '1';

/** @type {import('@docusaurus/types').Config} */
const config = {
  title: 'Graft',
  tagline: 'In-process UI testing and documentation screenshots for WPF',
  url: 'https://yukikeda.github.io',
  baseUrl: forFiles ? '/' : '/Graft/',
  ...(forFiles ? { future: { experimental_router: 'hash' } } : {}),
  trailingSlash: true,
  onBrokenLinks: 'throw',
  onBrokenAnchors: 'throw',
  markdown: {
    format: 'detect',
    mermaid: true,
    hooks: {
      onBrokenMarkdownLinks: 'throw',
      onBrokenMarkdownImages: 'throw',
    },
  },
  i18n: {
    defaultLocale: 'en',
    locales: ['en', 'ja'],
    localeConfigs: {
      en: { label: 'English', htmlLang: 'en' },
      ja: { label: '日本語', htmlLang: 'ja' },
    },
  },
  presets: [
    [
      'classic',
      /** @type {import('@docusaurus/preset-classic').Options} */
      ({
        docs: {
          path: '../docs/guide',
          routeBasePath: '/',
          sidebarPath: './sidebars.js',
        },
        blog: false,
        pages: false,
        theme: {},
      }),
    ],
  ],
  themes: [
    '@docusaurus/theme-mermaid',
    ...(forFiles
      ? []
      : [
          [
            '@easyops-cn/docusaurus-search-local',
            {
              docsDir: '../docs/guide',
              docsRouteBasePath: '/',
              indexBlog: false,
              indexPages: false,
              language: ['en', 'ja'],
              hashed: true,
            },
          ],
        ]),
  ],
  plugins: [
    // @docusaurus/theme-mermaid imports optional @mermaid-js/layout-elk behind a false flag,
    // and webpack still attempts to resolve it under pnpm. Alias it away while unused.
    () => ({
      name: 'graft-no-mermaid-elk',
      configureWebpack: (_config, isServer) =>
        isServer ? {} : { resolve: { alias: { '@mermaid-js/layout-elk': false } } },
    }),
  ],
  themeConfig: {
    colorMode: { respectPrefersColorScheme: true },
    prism: { additionalLanguages: ['csharp', 'json', 'powershell', 'bash'] },
    navbar: {
      title: 'Graft',
      items: [
        { type: 'localeDropdown', position: 'right' },
        { href: 'https://github.com/YUKIKEDA/Graft', label: 'GitHub', position: 'right' },
      ],
    },
  },
};

export default config;
