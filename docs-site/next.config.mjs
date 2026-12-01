import nextra from 'nextra'

const withNextra = nextra({
  theme: 'nextra-theme-docs',
  themeConfig: './theme.config.jsx'
})

// NEXT_PUBLIC_BASE_PATH is set by the GitHub Pages workflow (e.g. "/codemap").
const basePath = process.env.NEXT_PUBLIC_BASE_PATH ?? ''

export default withNextra({
  output: 'export',
  basePath,
  assetPrefix: basePath || undefined,
  trailingSlash: true,
  images: { unoptimized: true },
  reactStrictMode: true
})
