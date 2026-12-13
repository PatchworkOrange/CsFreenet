using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/*
 * This program is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA 02111-1307, USA.
 */
/**
 * Test case for {@link freenet.support.HTMLNode} class.
 *
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class HTMLNodeTest {
    public HTMLNodeTest() { SetUp(); }

	
	private HTMLNode exampleNodeNonEmpty;
	private HTMLNode exampleNodeEmpty;
	
	/** Example node name in ASCII only. Not permitted to be empty. */
	private static string SAMPLE_OKAY_NODE_NAME_NON_EMPTY = "sampleNode";
	
	/** Example node name in ASCII only. Not permitted to be empty. It must be on the 
	 * EmptyTag list, so we use a real tag name */
	private static string SAMPLE_OKAY_NODE_NAME_EMPTY = "area";
	
	/** Example node name that includes an invalid char. */
	private static string SAMPLE_WRONG_NODE_NAME = "s\u03a2mpleNode";
	
	/* example node attribute in ASCII only. */
	private static string SAMPLE_OKAY_ATTRIBUTE_NAME = "sampleAttributeName";

	/** Example attribute name that includes an invalid char. */
	private static string SAMPLE_WRONG_ATTRIBUTE_NAME = "s\u03a2mpleAttributeName";

	//example node attribute value that includes a not ASCII char [Greek epsilon]
	private static string SAMPLE_ATTRIBUTE_VALUE = "sampleAttribut\u03b5Value";
	
	//example node content that includes a not ASCII char [Greek omicron]
	private static string SAMPLE_NODE_CONTENT = "sampleNodeC\u03bfntent";
	
		public void SetUp() {
		exampleNodeNonEmpty = null;
		exampleNodeEmpty = null;
		try {
			exampleNodeNonEmpty = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
			exampleNodeEmpty = new HTMLNode(SAMPLE_OKAY_NODE_NAME_EMPTY);
		} catch (ArgumentException iae1) {
			fail("Unexpected exception thrown!");
		}
		assertNotNull(exampleNodeNonEmpty);
		assertNotNull(exampleNodeEmpty);
		assertEquals(0, exampleNodeEmpty.children.Count);
		assertEquals(0, exampleNodeNonEmpty.children.Count);
	}
	
	/**
	 * Tests HTMLNode(string,string,string,string) constructor
	 * using non-ASCII chars
	 */
	[Fact]
	public void TestHTMLNode_StringStringStringString_WrongNodeName() {
		try {
			new HTMLNode(SAMPLE_WRONG_NODE_NAME, SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, SAMPLE_NODE_CONTENT);
			fail("Expected exception not thrown!");
		} catch (ArgumentException iae1) {
		}
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, SAMPLE_NODE_CONTENT);
		} catch (ArgumentException iae1) {
			fail("Unexpected exception thrown!");
		}
	}
	
	[Fact]
	public void TestHTMLNode_StringStringStringString_WrongAttributeName() {
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, SAMPLE_WRONG_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, SAMPLE_NODE_CONTENT);
			fail("Expected exception not thrown!");
		} catch (ArgumentException iae1) {
		}
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, SAMPLE_NODE_CONTENT);
		} catch (ArgumentException iae1) {
			fail("Unexpected exception thrown!");
		}
	}
	
	/**
	 * Tests HTMLNode(string,string[],string[],string) constructor
	 * verifying if all attributes are correctly inserted
	 */
	[Fact]
	public void TestHTMLNode_AttributesArray() {
		int size = 100;
		string[] methodAttributesName = new string[size];
		string[] methodAttributesValue = new string[size];
		for (int i=0;i<size;i++) {
			methodAttributesName[i] = "AttributeName" + i;
			methodAttributesValue[i] = "Value " + i;
		}
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				methodAttributesName,methodAttributesValue,
				SAMPLE_NODE_CONTENT);
		//checks presence
		for(int i=0;i<size;i++)
			assertEquals(methodAttributesValue[i],
					methodHTMLNode.GetAttribute(methodAttributesName[i]));
		//checks size
		assertEquals(size,methodHTMLNode.GetAttributes().Count);
	}
	
	/**
	 * Tests addAttribute(string,string) method
	 * adding the same attribute many times
	 * and verifying it keeps only one
	 * reference to it.
	 */
	[Fact]
	public void TestSameAttributeManyTimes() {
		int times = 100;
		string methodAttributeName = "exampleAttributeName";
		string methodAttributeValue = "exampleAttributeValue";
		for (int i = 0; i < times; i++) {
			exampleNodeNonEmpty.AddAttribute(methodAttributeName,methodAttributeValue);
			assertEquals(exampleNodeNonEmpty.GetAttributes().Count,1);
		}
	}
	
	/**
	 * Tests addChild(HTMLNode) method
	 * adding the Node itself as its
	 * child. The method should rise an exception
	 */
	[Fact]
	public void TestAddChildUsingTheNodeItselfAsChild() {
		try {
			exampleNodeNonEmpty.AddChild(exampleNodeNonEmpty);
	    	fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests addChildren(HTMLNode[]) method
	 * adding the Node itself as its
	 * child. The method should rise an exception
	 */
	[Fact]
	public void TestAddChildrenUsingTheNodeItselfAsChild() {
		HTMLNode[] methodHTMLNodesArray = new HTMLNode[] {new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY),
										   exampleNodeNonEmpty,
										   new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY+"1")};
		try {
			exampleNodeNonEmpty.AddChildren(methodHTMLNodesArray);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests addChild(string) method
	 * using the same name every time
	 * and verifying that a real new 
	 * HTML is always added.
	 */
	[Fact]
	public void TestAddChildSameName() {
		int times = 100;
		for (int i = 1; i<=times; i++) {
			exampleNodeNonEmpty.AddChild(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
			assertEquals(exampleNodeNonEmpty.children.Count,i);
		}
	}
	
	/**
	 * Tests addChild(HTMLNode) method
	 * verifying the behavior when adding
	 * the same HTMLNode instance two times.
	 * It should raise an IllegalArgument exception.
	 */
	[Fact]
	public void TestAddChildSameObject() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		exampleNodeNonEmpty.AddChild(methodHTMLNode);
		try {
			exampleNodeNonEmpty.AddChild(methodHTMLNode);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests addChildren(HTMLNode[]) method
	 * verifying the behavior when adding
	 * the same HTMLNode instance two times.
	 */
	[Fact]
	public void TestAddChildrenSameObject() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		HTMLNode[] methodHTMLNodesArray = new HTMLNode[] {methodHTMLNode,
										   methodHTMLNode};
		try {
			exampleNodeNonEmpty.AddChildren(methodHTMLNodesArray);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests addChildren(string,string,string) method
	 * verifying if the child is correctly added
	 * and if it generates good output using generate() method.
	 */
	[Fact]
	public void TestAddChild_StringStringString() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_EMPTY);
		methodHTMLNode.AddChild(SAMPLE_OKAY_NODE_NAME_EMPTY, 
				SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE);
		List<HTMLNode> childrenList = methodHTMLNode.children;
		assertEquals(1,childrenList.Count);
		assertEquals(GenerateNoContentNodeOutput(SAMPLE_OKAY_NODE_NAME_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE),
				childrenList[0].Generate());
	}
	
	/**
	 * Tests addChildren(string,string,string,string) method
	 * verifying if the child is correctly added
	 * and if it generates good output using generate() method.
	 */
	[Fact]
	public void TestAddChild_StringStringStringString() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		methodHTMLNode.AddChild(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, 
				SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		List<HTMLNode> childrenList = methodHTMLNode.children;
		assertEquals(1,childrenList.Count);
		assertEquals(GenerateFullNodeOutput(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, 
				SAMPLE_NODE_CONTENT),
					childrenList[0].Generate());
	}
	
	/**
	 * Tests addChildren(string,string[],string[]) method
	 * verifying if the child is correctly added
	 * and the child attributes are corrects.
	 */
	[Fact]
	public void TestAddChild_StringArrayArray() {
		string[] methodAttributesNamesArray = new string[] {"firstName","secondName","thirdName"};
		string[] methodAttributesValuesArray = new string[] {"firstValue","secondValue","thirdValue"};
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		methodHTMLNode.AddChild(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, 
				methodAttributesNamesArray, methodAttributesValuesArray);
		TestSingleChildAttributes(methodHTMLNode, 
				methodAttributesNamesArray, methodAttributesValuesArray);
	}
	
	/**
	 * Tests addChildren(string,string[],string[],string) method
	 * verifying if the child is correctly added
	 * and the child attributes are corrects.
	 */
	[Fact]
	public void TestAddChild_StringArrayArrayString() {
		string[] methodAttributesNamesArray = new string[] {"firstName","secondName","thirdName"};
		string[] methodAttributesValuesArray = new string[] {"firstValue","secondValue","thirdValue"};
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		methodHTMLNode.AddChild(SAMPLE_OKAY_NODE_NAME_NON_EMPTY, 
				methodAttributesNamesArray, methodAttributesValuesArray,
				SAMPLE_NODE_CONTENT);
		TestSingleChildAttributes(methodHTMLNode, 
				methodAttributesNamesArray, methodAttributesValuesArray);
	}
	
	/**
	 * Check the passed HTMLNode only child attributes
	 * @param aHTMLNode where we fetch the only child
	 * @param attibutesNames the attributes names to check
	 * @param attributesValues the attributes values to check
	 */
	private void TestSingleChildAttributes(HTMLNode aHTMLNode,string[] attibutesNames, string[] attributesValues) {
		List<HTMLNode> childrenList = aHTMLNode.children;
		assertEquals(1,childrenList.Count);
		HTMLNode childHTMLNode = childrenList[0];
		assertEquals(attibutesNames.Length,childHTMLNode.GetAttributes().Count);
		for(int i = 0 ; i<attibutesNames.Length;i++)
			assertEquals(attributesValues[i],
					childHTMLNode.GetAttribute(attibutesNames[i]));
	}
	
	/**
	 * Tests getContent() method using
	 * common sample HTMLNode, and "#"
	 * "%" named nodes
	 */
	[Fact]
	public void TestGetContent() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		assertNull(methodHTMLNode.GetContent());
		
		methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,SAMPLE_NODE_CONTENT);
		//since the HTMLNode name is not "#", or "%",
		//the content will be a new child with the "#" name
		assertEquals(SAMPLE_NODE_CONTENT,
				methodHTMLNode.children[0].GetContent());
		assertNull(methodHTMLNode.GetContent());
		
		methodHTMLNode = new HTMLNode("#",SAMPLE_NODE_CONTENT);
		assertEquals(SAMPLE_NODE_CONTENT,
				methodHTMLNode.GetContent());
		methodHTMLNode = new HTMLNode("%",SAMPLE_NODE_CONTENT);
		assertEquals(SAMPLE_NODE_CONTENT,
				methodHTMLNode.GetContent());
	}
	
	/**
	 * Tests getAttribute() method using
	 * common sample HTMLNode, and "#"
	 * "%" named nodes
	 */
	[Fact]
	public void TestGetAttribute() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		assertNull(methodHTMLNode.GetAttribute(SAMPLE_OKAY_ATTRIBUTE_NAME));
		
		methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE);
		assertEquals(SAMPLE_ATTRIBUTE_VALUE,methodHTMLNode.GetAttribute(SAMPLE_OKAY_ATTRIBUTE_NAME));
		methodHTMLNode = new HTMLNode("#",SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE);
		assertEquals(SAMPLE_ATTRIBUTE_VALUE,methodHTMLNode.GetAttribute(SAMPLE_OKAY_ATTRIBUTE_NAME));
		methodHTMLNode = new HTMLNode("%",SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE);
		assertEquals(SAMPLE_ATTRIBUTE_VALUE,methodHTMLNode.GetAttribute(SAMPLE_OKAY_ATTRIBUTE_NAME));
	}
	
	/**
	 * Tests getAttributes() and setAttribute(string,string)
	 * methods verifying if attributes are correctly
	 * inserted and fetched.
	 */
	[Fact]
	public void TestAddGetAttributes() {
		int attributesNumber = 100;
		string methodAttributeName = "";
		string counterString = "";
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		for (int i=0; i<attributesNumber; i++) {
			counterString = Convert.ToString(i);
			methodAttributeName = "attribute " + counterString; 
			assertEquals(i,methodHTMLNode.GetAttributes().Count);
			methodHTMLNode.AddAttribute(methodAttributeName,counterString);
			assertEquals(counterString,methodHTMLNode.GetAttribute(methodAttributeName));
			assertEquals(counterString,methodHTMLNode.GetAttributes()[methodAttributeName]);
		}
	}
	
	/**
	 * Tests addAttribute(string,string) method
	 * trying to insert an attribute with a null
	 * as name value. It should rise an
	 * IllegalArgument exception 
	 */
	[Fact]
	public void TestAddAttribute_nullAttributeName() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		try {
			methodHTMLNode.AddAttribute(null,SAMPLE_ATTRIBUTE_VALUE);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests addAttribute(string,string) method
	 * trying to insert an attribute with a null
	 * as attribute value. It should rise an
	 * IllegalArgument exception 
	 */
	[Fact]
	public void TestAddAttribute_nullAttributeValue() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY);
		try {
			methodHTMLNode.AddAttribute(SAMPLE_WRONG_ATTRIBUTE_NAME,null);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests HTMLNode(string,string,string,string) and
	 * HTMLNode(string,string,string) constructors 
	 * trying to create a node that has attribute name 
	 * null. It should raise an IllegalArgument exception
	 */
	[Fact]
	public void TestHTMLNode_nullAttributeName() {
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
					null,SAMPLE_ATTRIBUTE_VALUE,
					SAMPLE_NODE_CONTENT);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
					null,SAMPLE_ATTRIBUTE_VALUE);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests HTMLNode(string,string,string,string) and
	 * HTMLNode(string,string,string) constructors 
	 * trying to create a node that has attribute value 
	 * null. It should raise an IllegalArgument exception
	 */
	[Fact]
	public void TestHTMLNode_nullAttributeValue() {
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
					SAMPLE_WRONG_ATTRIBUTE_NAME,null,
					SAMPLE_NODE_CONTENT);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
					SAMPLE_WRONG_ATTRIBUTE_NAME,null);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Tests HTMLNode(string,string[],string[],string) 
	 * constructor trying to create a node that has
	 * attributes name null. It should raise an
	 * IllegalArgument exception
	 */
	[Fact]
	public void TestHTMLNodeArray_nullAttributeName() {
		string[] methodAttributesNameArray = new string[] {"first",null,"after"};
		string[] methodAttributesValueArray = new string[] {SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_ATTRIBUTE_VALUE,SAMPLE_ATTRIBUTE_VALUE};
		TestHTMLNodeArray_null(methodAttributesNameArray, methodAttributesValueArray);
	}
	
	/**
	 * Tests HTMLNode(string,string[],string[],string) 
	 * constructor trying to create a node that has
	 * attributes value null. It should raise an
	 * IllegalArgument exception
	 */
	[Fact]
	public void TestHTMLNodeArray_nullAttributeValue() {
		string[] methodAttributesNameArray = new string[] {SAMPLE_WRONG_ATTRIBUTE_NAME,
				SAMPLE_WRONG_ATTRIBUTE_NAME,SAMPLE_WRONG_ATTRIBUTE_NAME};
		string[] methodAttributesValueArray = new string[] {"first",null,"after"};
		TestHTMLNodeArray_null(methodAttributesNameArray, methodAttributesValueArray);
	}
	
	/**
	 * Tests HTMLNode(string,string[],string[],string) 
	 * constructor trying to create a node that has
	 * different length for attributes names array and
	 * attributes values array. It should raise an
	 * IllegalArgument exception
	 */
	[Fact]
	public void TestHTMLNode_attributeArrays_differentLengths() {
		string[] methodAttributesNameArray = new string[] {SAMPLE_WRONG_ATTRIBUTE_NAME,
				SAMPLE_WRONG_ATTRIBUTE_NAME};
		string[] methodAttributesValueArray = new string[] {SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_ATTRIBUTE_VALUE,SAMPLE_ATTRIBUTE_VALUE};
		TestHTMLNodeArray_null(methodAttributesNameArray, methodAttributesValueArray);
	}
	
	/**
	 * Tests if the passed arrays raise an ArgumentException
	 * using them to create a new HTMLNode (i.e. one of the name or value
	 * must be null)
	 * @param attributesNames the array of attribute names
	 * @param attributesValues the array of attribute values
	 */
	private void TestHTMLNodeArray_null(string[] attributesNames, string[] attributesValues) {
		try {
			new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
					attributesNames,attributesValues,
					SAMPLE_NODE_CONTENT);
			fail("Expected Exception Error Not Thrown!"); } 
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}
	
	/**
	 * Fetches the first line of a string
	 * @param aString the string to consider
	 * @return the first line of the string
	 */
	private string ReadFirstLine(string aString) {
		int newLineIndex = aString.IndexOf('\n');
		if ( newLineIndex == -1)
			return aString;
		return aString.Substring(0,newLineIndex);
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode that has "textarea","div","a"
	 * as node name, since they generates a different
	 * output from all other names.
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_textareaDivA() {
		HTMLNode methodHTMLNode;
		string[] nodeNamesArray = new string[] {"textarea","div","a"};
		for(int i=0;i<nodeNamesArray.Length;i++) {
			bool newlines = HTMLNode.NewlineOpen(nodeNamesArray[i]);
			methodHTMLNode = new HTMLNode(nodeNamesArray[i],
					SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE);
			assertEquals(GenerateFullNodeOutput(nodeNamesArray[i], 
					SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,"", newlines),
					methodHTMLNode.Generate());
		}	
	}
	
	/**
	 * Tests generate() method when the
	 * node has a special name
	 * (i.e. "div","form","input","script","table","tr","td")
	 * and a child
	 */
	[Fact]
	public void TestGenerate_fromHTMLNodeWithChild_SpecialNames() {
		HTMLNode methodHTMLNode;
		string[] nodeNamesArray = new string[] {"div","form",// input is an empty element!
				"script","table","tr","td"};
		HTMLNode methodChildNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		for(int i=0;i<nodeNamesArray.Length;i++) {
			methodHTMLNode = new HTMLNode(nodeNamesArray[i],
					SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
					SAMPLE_NODE_CONTENT);
			methodHTMLNode.AddChild(methodChildNode);
			
			assertEquals(("<"+nodeNamesArray[i]+" ").ToLowerInvariant() + 
					SAMPLE_OKAY_ATTRIBUTE_NAME + "=" +
					 "\""+SAMPLE_ATTRIBUTE_VALUE+"\">\n" +
					 // FIXME why is this using 2 tabs? I don't understand ...
					 "\t\t"+SAMPLE_NODE_CONTENT +
					 
					 //child
					 GenerateFullNodeOutput(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
							 SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, 
								SAMPLE_NODE_CONTENT) +
					 "\n\t"+
					 ("</"+nodeNamesArray[i]+">\n").ToLowerInvariant()
					 +"\t",
					 
					 methodHTMLNode.Generate());
		}
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode with only the name.
	 * The resulting string should be in the form:
	 * <node_name />
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_String() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_EMPTY);
		assertEquals(("<"+SAMPLE_OKAY_NODE_NAME_EMPTY+" />").ToLowerInvariant(),
					methodHTMLNode.Generate());
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode with the name and content.
	 * The resulting string should be in the form:
	 * <node_name>Node_Content</node_name>
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_StringString() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,SAMPLE_NODE_CONTENT);
		assertEquals(("<"+SAMPLE_OKAY_NODE_NAME_NON_EMPTY+">").ToLowerInvariant() + 
					 SAMPLE_NODE_CONTENT +
					 ("</"+SAMPLE_OKAY_NODE_NAME_NON_EMPTY+">").ToLowerInvariant(),
					methodHTMLNode.Generate());
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode with the name, an attribute and its value.
	 * The resulting string should be in the form:
	 * <node_name Attribute_Name="Attribute_Value" />
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_StringStringString() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE);
		assertEquals(GenerateNoContentNodeOutput(SAMPLE_OKAY_NODE_NAME_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE),
					methodHTMLNode.Generate());
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode with the name, an attribute and its value.
	 * The resulting string should be in the form:
	 * <node_name Attribute_Name="Attribute_Value">Node_Content</node_name>
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_StringStringStringString() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		assertEquals(GenerateFullNodeOutput(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, 
				SAMPLE_NODE_CONTENT),
					methodHTMLNode.Generate());
	}
	
	/**
	 * Generates the correct output for the HTMLNode.Generate() method
	 * when called from a single node having only a name and an attribute
	 * name and value
	 * @param aName the HTMLNode name
	 * @param aAttributeName the HTMLNode attribute name
	 * @param aAttributeValue the HTMLNode attribute value
	 * @return the correct output expected by HTMLNode.Generate() method
	 */
	private string GenerateNoContentNodeOutput(string aName, string aAttributeName, string aAttributeValue) {
		return ("<"+aName+" ").ToLowerInvariant() + 
		aAttributeName + "=" +
		 "\""+aAttributeValue+"\""+
		 " />";
	}

	private string GenerateFullNodeOutput(string aName, string aAttributeName, string aAttributeValue, string aContent) {
		return GenerateFullNodeOutput(aName, aAttributeName, aAttributeValue, aContent, false);
	}
	
	/**
	 * Generates the correct output for the HTMLNode.Generate() method
	 * when called from a single node having the specified parameters
	 * @param aName the HTMLNode name
	 * @param aAttributeName the HTMLNode attribute name
	 * @param aAttributeValue the HTMLNode attribute value
	 * @param aContent the HTMLNode content
	 * @return the correct output expected by HTMLNode.Generate() method
	 */
	private string GenerateFullNodeOutput(string aName, string aAttributeName, string aAttributeValue, string aContent, bool indent) {
		System.Text.StringBuilder sb = new System.Text.StringBuilder();
		sb.Append("<"+aName.ToLowerInvariant()+" ");
		sb.Append(aAttributeName + "=");
		sb.Append("\""+aAttributeValue+"\">");
		string indenting = indent ? "\n\t" : "";
		if(aContent.Length != 0)
			sb.Append(indenting + aContent);
		sb.Append(indenting + ("</"+aName+">").ToLowerInvariant());
		if(indent) sb.Append(indenting);
		return sb.ToString();
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode that has a child.
	 * <node_name Attribute_Name="Attribute_Value">Node_Content
	 * <child_node_name child_Attribute_Name="child_Attribute_Value">child_Node_Content</child_node_name>
	 * </node_name>
	 */
	[Fact]
	public void TestGenerate_HTMLNode_withChild() {
		HTMLNode methodHTMLNode = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		HTMLNode methodHTMLNodeChild = new HTMLNode(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		
		methodHTMLNode.AddChild(methodHTMLNodeChild);
		
		assertEquals(("<"+SAMPLE_OKAY_NODE_NAME_NON_EMPTY+" ").ToLowerInvariant() + 
				SAMPLE_OKAY_ATTRIBUTE_NAME + "=" +
				 "\""+SAMPLE_ATTRIBUTE_VALUE+"\">" +
				 SAMPLE_NODE_CONTENT +
				 
				 //child
				 GenerateFullNodeOutput(SAMPLE_OKAY_NODE_NAME_NON_EMPTY,
						 SAMPLE_OKAY_ATTRIBUTE_NAME, SAMPLE_ATTRIBUTE_VALUE, 
							SAMPLE_NODE_CONTENT) +
				 
				 ("</"+SAMPLE_OKAY_NODE_NAME_NON_EMPTY+">").ToLowerInvariant(),
				 methodHTMLNode.Generate());
	}
	
	/**
	 * Tests generate() method with a
	 * HTMLNode that has "%" as name.
	 * The expected output is just the HTMLNode content
	 */
	[Fact]
	public void TestGenerate_fromHTMLNode_percentName() {
		HTMLNode methodHTMLNode = new HTMLNode("%",
				SAMPLE_OKAY_ATTRIBUTE_NAME,SAMPLE_ATTRIBUTE_VALUE,
				SAMPLE_NODE_CONTENT);
		assertEquals(SAMPLE_NODE_CONTENT,
				methodHTMLNode.Generate());
	}
	
	/**
	 * Tests HTMLDoctype.Generate() method
	 * comparing the result with the expected
	 * string. It is useful for regression tests.
	 */
	[Fact]
	public void TestHTMLDoctype_generate() {
		string sampleDocType = "html";
		string sampleSystemUri = "-//W3C//DTD XHTML 1.1//EN";
		HTMLNode methodHTMLNodeDoc = new HTMLNode.HTMLDoctype(sampleDocType,sampleSystemUri);
		methodHTMLNodeDoc.AddChild(SAMPLE_OKAY_NODE_NAME_EMPTY);
		string generatedString = methodHTMLNodeDoc.Generate();
		//consider only the HTMLDocType generated text
		assertEquals("<!DOCTYPE "+sampleDocType+" PUBLIC \""+sampleSystemUri+"\">", 	
				ReadFirstLine(generatedString));
		
	}

}
