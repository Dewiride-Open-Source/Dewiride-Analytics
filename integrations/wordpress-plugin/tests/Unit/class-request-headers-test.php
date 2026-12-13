<?php
/**
 * Tests for reading the request.
 *
 * @package Dewiride_Analytics
 */

namespace Dewiride\Analytics\WordPress\Tests\Unit;

use Dewiride\Analytics\WordPress\Request_Headers;

/**
 * Every value is cleaned as it is read: text as WordPress cleans text, web addresses keeping their
 * escapes, and the path as an address may hold it.
 */
final class Request_Headers_Test extends Test_Case {

	/**
	 * A header is read by its name, with WordPress's slashes taken off.
	 */
	public function test_a_header_is_read_by_its_name(): void {
		$this->given_request(
			array(
				'HTTP_SEC_FETCH_DEST' => 'document',
				'HTTP_SEC_CH_UA'      => '"Chromium";v="142", "Not_A Brand";v="99"',
			)
		);

		self::assertSame( 'document', Request_Headers::header( 'Sec-Fetch-Dest' ) );
		self::assertSame( '"Chromium";v="142", "Not_A Brand";v="99"', Request_Headers::header( 'Sec-CH-UA' ) );
		self::assertSame( '', Request_Headers::header( 'Sec-Purpose' ) );
	}

	/**
	 * Text is cleaned as WordPress cleans text, and of control characters.
	 */
	public function test_text_is_cleaned_as_wordpress_cleans_text(): void {
		$this->given_request( array( 'HTTP_USER_AGENT' => "Mozilla/5.0 <script>\x00\x1b (compatible;  ExampleBot/1.0)\t" ) );

		self::assertSame( 'Mozilla/5.0 (compatible; ExampleBot/1.0)', Request_Headers::header( 'User-Agent' ) );
	}

	/**
	 * Text that is not UTF-8 is emptied, and long text cut.
	 */
	public function test_invalid_text_is_emptied_and_long_text_cut(): void {
		$this->given_request(
			array(
				'HTTP_ACCEPT_LANGUAGE' => "en-GB\xff\xfe",
				'HTTP_USER_AGENT'      => str_repeat( 'a', 2000 ),
			)
		);

		self::assertSame( '', Request_Headers::header( 'Accept-Language' ) );
		self::assertSame( 1024, strlen( Request_Headers::header( 'User-Agent' ) ) );
		self::assertSame( 'aaa', Request_Headers::header( 'User-Agent', 3 ) );
	}

	/**
	 * A web address and the query keep their percent escapes, and lose only the characters no web
	 * address holds.
	 */
	public function test_a_web_address_keeps_its_escapes(): void {
		$this->given_request(
			array(
				'HTTP_REFERER' => "https://example.org/caf%C3%A9/ <b>\xff",
				'QUERY_STRING' => 'rest%5Froute=/wp/v2/posts&s=caf%C3%A9',
			)
		);

		self::assertSame( 'https://example.org/caf%C3%A9/<b>', Request_Headers::web_address( 'Referer', 100 ) );
		self::assertSame( 'https://example', Request_Headers::web_address( 'Referer', 15 ) );
		self::assertSame( 'rest%5Froute=/wp/v2/posts&s=caf%C3%A9', Request_Headers::query( 1024 ) );
		self::assertSame( '', Request_Headers::web_address( 'Origin', 100 ) );
	}

	/**
	 * Something that is not text reads as absent.
	 */
	public function test_a_value_that_is_not_text_reads_as_absent(): void {
		$this->given_request(
			array(
				'REMOTE_ADDR'  => array( '203.0.113.7' ),
				'QUERY_STRING' => array( 'rest_route' => '/' ),
			)
		);

		self::assertSame( '', Request_Headers::server( 'REMOTE_ADDR' ) );
		self::assertSame( '', Request_Headers::query( 1024 ) );
	}

	/**
	 * The method is read in capitals.
	 */
	public function test_the_method_is_read_in_capitals(): void {
		$this->given_request( array( 'REQUEST_METHOD' => 'head' ) );

		self::assertSame( 'HEAD', Request_Headers::method() );
	}

	/**
	 * Paths, as requested and as the report holds them.
	 *
	 * @return array<string, array{mixed, string}>
	 */
	public function paths(): array {
		return array(
			'an ordinary path'               => array( '/posts/hello/', '/posts/hello/' ),
			'its query and fragment'         => array( '/posts/hello/?utm_source=mail&email=a@b.example#top', '/posts/hello/' ),
			'a probe, kept as it was sent'   => array( '/.env', '/.env' ),
			'characters no address holds'    => array( '/<script>alert(1)</script> x', '/scriptalert(1)/script%20x' ),
			'characters a path may not hold' => array( '/a|b', '/a%7Cb' ),
			'bytes that are not ASCII'       => array( "/caf\xc3\xa9", '/caf%C3%A9' ),
			'escapes already written'        => array( '/caf%C3%A9', '/caf%C3%A9' ),
			'a % that starts no escape'      => array( '/100%', '/100%25' ),
			'square brackets'                => array( '/docs/[draft]/', '/docs/%5Bdraft%5D/' ),
			'a whole address'                => array( 'http://example.com/wp-login.php?x=1', '/wp-login.php' ),
			'a path without its first slash' => array( 'wp-login.php', '/wp-login.php' ),
			'nothing'                        => array( '', '/' ),
			'something that is not text'     => array( array( '/posts' ), '/' ),
		);
	}

	/**
	 * The path is kept as asked for, and written as an address may hold it.
	 *
	 * @dataProvider paths
	 *
	 * @param mixed  $requested The request's path, as the web server gives it.
	 * @param string $expected  The path the report holds.
	 */
	public function test_the_path_is_kept_as_asked_for( $requested, string $expected ): void {
		$this->given_request( array( 'REQUEST_URI' => $requested ) );

		self::assertSame( $expected, Request_Headers::requested_path() );
	}

	/**
	 * A request without a path asked for the home page.
	 */
	public function test_a_request_without_a_path_asked_for_the_home_page(): void {
		$this->given_request( array() );

		self::assertSame( '/', Request_Headers::requested_path() );
	}

	/**
	 * A list of addresses longer than the limit keeps its end, which is what the proxies wrote, and
	 * loses its first entries, the one cut in two among them.
	 */
	public function test_a_long_list_keeps_its_end(): void {
		$this->given_request( array( 'HTTP_X_FORWARDED_FOR' => str_repeat( '1', 30 ) . ', 66.249.66.1, 203.0.113.7' ) );

		self::assertSame( '203.0.113.7', Request_Headers::list_end( 'X-Forwarded-For', 20 ) );
		self::assertSame( str_repeat( '1', 30 ) . ',66.249.66.1,203.0.113.7', Request_Headers::list_end( 'X-Forwarded-For', 100 ) );
	}

	/**
	 * A byte that is not UTF-8 is dropped from a list, and leaves the rest of it as it was.
	 */
	public function test_a_list_is_not_emptied_by_a_byte_that_is_not_utf8(): void {
		$this->given_request( array( 'HTTP_X_FORWARDED_FOR' => "\xff\xfe, 203.0.113.7" ) );

		self::assertSame( ',203.0.113.7', Request_Headers::list_end( 'X-Forwarded-For', 100 ) );
		self::assertSame( '', Request_Headers::list_end( 'X-Real-IP', 100 ) );
	}

	/**
	 * A request a security plugin refused before WordPress slashed it has WordPress's slashes taken
	 * off all the same, which drops the backslashes it held, and is otherwise read as sent.
	 */
	public function test_a_request_wordpress_has_not_slashed_loses_its_backslashes(): void {
		$this->given_request(
			array(
				'HTTP_USER_AGENT'      => 'Probe "1" \\ 2',
				'HTTP_X_FORWARDED_FOR' => '203.0.113.7',
				'REQUEST_URI'          => '/a\\b',
			),
			false
		);

		self::assertSame( 'Probe "1" 2', Request_Headers::header( 'User-Agent' ) );
		self::assertSame( '203.0.113.7', Request_Headers::list_end( 'X-Forwarded-For', 100 ) );
		self::assertSame( '/ab', Request_Headers::requested_path() );
	}
}
