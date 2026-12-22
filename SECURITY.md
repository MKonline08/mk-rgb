# Security reporting

Report vulnerabilities privately through the repository's GitHub security advisory page when it is enabled. If it is not, open a short issue that asks for a private contact, without details of the problem. Never post keys, full logs or working exploits in public.

What matters most:

- the Windows service, which runs with full rights: who may use its named pipe, and which fan commands it accepts
- where OpenRGB, the PawnIO driver and extensions come from
- the local web address for games and scripts, which needs a key and can never change fans

The app only goes online for the new version check, which is off by default.
